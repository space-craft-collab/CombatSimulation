import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { listOpenBattles } from './battles';
import type { OpenBattle } from './lobby';
import { OpenBattleList } from './open-battles.svelte';

vi.mock('./battles.ts', () => ({ listOpenBattles: vi.fn() }));

class FakeDocument extends EventTarget {
	visibilityState: DocumentVisibilityState = 'visible';

	setVisibility(state: DocumentVisibilityState): void {
		this.visibilityState = state;
		this.dispatchEvent(new Event('visibilitychange'));
	}
}

const listOpenBattlesMock = vi.mocked(listOpenBattles);

let fakeDocument: FakeDocument;

beforeEach(() => {
	vi.useFakeTimers();
	fakeDocument = new FakeDocument();
	vi.stubGlobal('document', fakeDocument);
	listOpenBattlesMock.mockReset().mockResolvedValue([]);
});

afterEach(() => {
	vi.unstubAllGlobals();
	vi.useRealTimers();
});

describe('OpenBattleList', () => {
	it('pauses after the time limit and stops polling on ticks and visibility changes', async () => {
		const list = new OpenBattleList('volcano', []);
		const stop = list.poll(4000, 10_000);

		await vi.advanceTimersByTimeAsync(4000);
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(1);
		expect(list.paused).toBe(false);

		await vi.advanceTimersByTimeAsync(6000);
		expect(list.paused).toBe(true);
		const callsAtPause = listOpenBattlesMock.mock.calls.length;

		await vi.advanceTimersByTimeAsync(20_000);
		fakeDocument.setVisibility('hidden');
		fakeDocument.setVisibility('visible');
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(callsAtPause);

		stop();
	});

	it('refreshes immediately and starts a new polling window when resumed', async () => {
		const updated: OpenBattle[] = [{ battleId: 'b-1', hostId: 'ada' }];
		listOpenBattlesMock.mockResolvedValue(updated);

		const list = new OpenBattleList('volcano', []);
		const stop = list.poll(4000, 10_000);

		await vi.advanceTimersByTimeAsync(10_000);
		expect(list.paused).toBe(true);
		const callsBeforeResume = listOpenBattlesMock.mock.calls.length;

		list.resume();
		await Promise.resolve();
		expect(list.paused).toBe(false);
		expect(list.battles).toEqual(updated);
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(callsBeforeResume + 1);

		await vi.advanceTimersByTimeAsync(4000);
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(callsBeforeResume + 2);

		// Stopping the original poll cleans up the resumed window as well.
		stop();
		await vi.advanceTimersByTimeAsync(20_000);
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(callsBeforeResume + 2);
	});

	it('skips polling ticks while the tab is hidden', async () => {
		fakeDocument.visibilityState = 'hidden';
		const list = new OpenBattleList('volcano', []);
		const stop = list.poll(4000, 10_000);

		await vi.advanceTimersByTimeAsync(8000);
		expect(listOpenBattlesMock).not.toHaveBeenCalled();

		fakeDocument.setVisibility('visible');
		expect(listOpenBattlesMock).toHaveBeenCalledTimes(1);

		stop();
	});
});
