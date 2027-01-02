#!/usr/bin/env bash
# Runs the backend image the way a deployment does and checks what
# only a container shows: it starts without root, answers on its
# port, and signs its silo off from the cluster when it is stopped.
#
#   docker build -t orleans-monster-arena .
#   scripts/check-image.sh orleans-monster-arena
#
# It needs no running database: outside Development the host does
# not connect to SQL Server until somebody asks for data, though
# it checks at startup that a Sql connection string is set (ADR-0011).
set -euo pipefail

cd "$(dirname "$0")/.."

image=${1:?usage: scripts/check-image.sh <image>}
project=oma-image-check
azurite=$project-azurite
app=$project-app
url=http://127.0.0.1:18080

# compose.yaml insists on the password, even when only Azurite runs.
export MSSQL_SA_PASSWORD=unused

clean_up() {
  docker rm --force "$app" "$azurite" >/dev/null 2>&1 || true
  docker compose -p "$project" down --volumes >/dev/null 2>&1 || true
}

fail() {
  echo "FAILED: $1" >&2
  if docker container inspect "$app" >/dev/null 2>&1; then
    docker logs --tail 30 "$app" >&2
  fi
  exit 1
}

trap clean_up EXIT
clean_up

user=$(docker image inspect --format '{{.Config.User}}' "$image")
case "${user%%:*}" in
  '' | 0 | root) fail "the image runs as root" ;;
esac

# The host shares Azurite's network, so it finds the storage on
# localhost; its own port is therefore published there as well.
docker compose --progress quiet -p "$project" run --detach --name "$azurite" \
  --publish 127.0.0.1:18080:8080 azurite >/dev/null
docker run --detach --name "$app" --network "container:$azurite" \
  --env ConnectionStrings__Sql="Server=127.0.0.1,1;Database=Unused;" \
  --env ConnectionStrings__TableStorage=UseDevelopmentStorage=true \
  "$image" >/dev/null

for ((i = 0; i < 60; i++)); do
  curl --silent --fail --max-time 2 --output /dev/null "$url/health" && break
  [[ $(docker inspect --format '{{.State.Running}}' "$app") == true ]] || fail "the host ended on its own"
  sleep 0.5
done
((i < 60)) || fail "the host did not answer within 30 seconds"

# Azure waits 30 seconds as well before it kills a container.
docker stop --time 30 "$app" >/dev/null

code=$(docker inspect --format '{{.State.ExitCode}}' "$app")
[[ $code == 0 ]] || fail "the host ended with exit code $code when it was stopped"
# Capture logs first so grep --quiet never causes SIGPIPE under pipefail.
logs=$(docker logs "$app" 2>&1)
grep --quiet --fixed-strings 'Orleans Silo stopped' <<<"$logs" || fail "the silo did not sign off"

echo "OK: runs as user $user, answers, and signs off when stopped."
