import { listOpenBattles } from './battles.ts';
import { LOBBY_POLL_LIMIT_MS, LOBBY_REFRESH_MS, type OpenBattle } from './lobby.ts';

/**
 * The battles of one arena that wait for a second player, kept
 * current while the picker is open. The API has no push for the
 * list, so it is read again every few seconds while the page is
 * visible, and at once when it becomes visible again. Polling
 * pauses after a time limit so an idle tab stops sending requests.
 */
export class OpenBattleList {
	#battles = $state<OpenBattle[]>([]);
	#paused = $state(false);
	#arenaId: string;
	// Answers can overtake each other; only the latest request's counts.
	#latest = 0;
	#intervalMs = LOBBY_REFRESH_MS;
	#limitMs = LOBBY_POLL_LIMIT_MS;
	#stopTimers: (() => void) | null = null;

	/**
	 * @param arenaId The arena whose list this is.
	 * @param initial The list the page was loaded with.
	 */
	constructor(arenaId: string, initial: OpenBattle[]) {
		this.#arenaId = arenaId;
		this.#battles = initial;
	}

	/** The open battles as last read. */
	get battles(): readonly OpenBattle[] {
		return this.#battles;
	}

	/** True once polling paused after its time limit. */
	get paused(): boolean {
		return this.#paused;
	}

	/** Reads the list again. A failed read keeps the last list; the next one tries again. */
	async refresh(): Promise<void> {
		const request = ++this.#latest;

		try {
			const battles = await listOpenBattles(this.#arenaId);

			if (request === this.#latest) {
				this.#battles = battles;
			}
		} catch {
			// See above: an arena that cannot be reached right now
			// shows the battles it listed last.
		}
	}

	/**
	 * Keeps the list current until `limitMs` passes, then pauses.
	 * Browser only.
	 *
	 * @returns Stops it again.
	 */
	poll(intervalMs: number = LOBBY_REFRESH_MS, limitMs: number = LOBBY_POLL_LIMIT_MS): () => void {
		this.#intervalMs = intervalMs;
		this.#limitMs = limitMs;
		this.#start();

		return () => {
			this.#stop();
		};
	}

	/** Reads the list now and starts another polling window. Browser only. */
	resume(): void {
		this.#start();
		void this.refresh();
	}

	#start(): void {
		this.#stop();
		this.#paused = false;

		const tick = () => {
			if (document.visibilityState === 'visible') {
				void this.refresh();
			}
		};
		const timer = setInterval(tick, this.#intervalMs);
		const limit = setTimeout(() => {
			this.#stop();
			this.#paused = true;
		}, this.#limitMs);
		document.addEventListener('visibilitychange', tick);

		this.#stopTimers = () => {
			clearInterval(timer);
			clearTimeout(limit);
			document.removeEventListener('visibilitychange', tick);
		};
	}

	#stop(): void {
		this.#stopTimers?.();
		this.#stopTimers = null;
	}
}
