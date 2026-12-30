<script lang="ts">
	import { resolve } from '$app/paths';
	import { player } from '#lib/arena/player.svelte.ts';
	import ArenaBackdrop from '#lib/components/ArenaBackdrop.svelte';
	import NicknameForm from '#lib/components/NicknameForm.svelte';
	import type { PageProps } from './$types';

	let { data }: PageProps = $props();

	let renaming = $state(false);
</script>

<svelte:head>
	<title>Orleans Monster Arena</title>
</svelte:head>

<div class="flex flex-col gap-8">
	<section class="max-w-2xl">
		<h1 class="text-2xl font-bold sm:text-3xl">Pick a team, fight the bot</h1>
		<p class="mt-2 text-slate-300 sm:text-lg">
			A turn-based monster battle. Every battle runs as an Orleans grain on the server; each round
			reaches this page live.
		</p>
	</section>

	{#if player.loaded && (!player.nickname || renaming)}
		<section
			class="max-w-xl rounded-lg border border-slate-700 bg-slate-900 p-4 sm:p-5"
			data-testid="nickname"
		>
			<h2 class="mb-3 text-lg font-semibold">
				{player.nickname ? 'Change your nickname' : 'First, choose a nickname'}
			</h2>
			<NicknameForm onsaved={() => (renaming = false)} />
		</section>
	{:else if player.nickname}
		<p class="text-sm text-slate-400">
			Playing as <span class="font-semibold text-slate-200">{player.nickname}</span>.
			<button class="underline" type="button" onclick={() => (renaming = true)}>Change</button>
		</p>
	{/if}

	<section>
		<h2 class="mb-3 text-lg font-semibold">Choose an arena</h2>
		<ul class="grid gap-3 sm:grid-cols-3 lg:gap-5">
			{#each data.arenas as arena (arena.id)}
				<li>
					<a
						class="group relative isolate flex aspect-16/7 items-end overflow-hidden rounded-lg border border-slate-700 bg-slate-900 p-4 text-lg font-semibold text-shadow-md hover:border-amber-300 sm:aspect-4/3 lg:p-5 lg:text-xl"
						href={resolve('/arenas/[arenaId]', { arenaId: arena.id })}
						data-testid="arena"
					>
						<ArenaBackdrop arenaId={arena.id} zoom />
						{arena.name}
					</a>
				</li>
			{:else}
				<li class="text-slate-400">No arena is open right now.</li>
			{/each}
		</ul>
	</section>
</div>
