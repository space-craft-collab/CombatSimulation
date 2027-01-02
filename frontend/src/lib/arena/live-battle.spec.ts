import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ArenaApiError } from './api';
import type { Battle, BattleEvent, Combatant, Move, RoundEvent } from './battle';
import { connectToBattleHub, type BattleHub } from './battle-hub';
import { findBattle, seatBot, submitMove } from './battles';
import { LiveBattle } from './live-battle.svelte';

vi.mock('./battle-hub.ts', () => ({ connectToBattleHub: vi.fn() }));
vi.mock('./battles.ts', () => ({ findBattle: vi.fn(), seatBot: vi.fn(), submitMove: vi.fn() }));

const PLAYER = 'ada';
const STRIKE: Move = { actorSlot: 0, targetSlot: 1, abilityId: 'strike' };
const HIT: RoundEvent = {
	kind: 'Ability',
	actorSlot: 0,
	targetSlot: 1,
	abilityId: 'strike',
	damage: 10,
	healing: 0,
	targetHitPoints: 20,
	effectiveness: 'Normal',
	effect: 'None'
};

function monster(slot: number, participantId: string, hitPoints: number): Combatant {
	return {
		slot,
		participantId,
		isBot: false,
		speciesId: 'ember-fox',
		hitPoints,
		maxHitPoints: 40,
		abilities: [],
		effects: []
	};
}

function battle(round: number, overrides: Partial<Battle> = {}): Battle {
	return {
		battleId: 'b-1',
		arenaId: 'volcano',
		status: 'InProgress',
		round,
		winnerId: null,
		turnDeadline: null,
		combatants: [monster(0, PLAYER, 40), monster(1, 'bob', 40)],
		difficulty: 'Normal',
		...overrides
	};
}

function delta(round: number, overrides: Partial<BattleEvent> = {}): BattleEvent {
	return {
		battleId: 'b-1',
		round,
		status: 'InProgress',
		winnerId: null,
		turnDeadline: null,
		events: [HIT],
		combatants: [monster(0, PLAYER, 40), monster(1, 'bob', 20)],
		...overrides
	};
}

/** The hub as the test drives it: what it answers, and what it sends. */
class FakeHub implements BattleHub {
	watch = vi.fn<BattleHub['watch']>();
	stop = vi.fn<BattleHub['stop']>().mockResolvedValue();
	roundResolved: (battleEvent: BattleEvent) => void = () => {};
	battleStarted: (battle: Battle) => void = () => {};
	reconnected: () => void = () => {};

	onRoundResolved(handler: (battleEvent: BattleEvent) => void): void {
		this.roundResolved = handler;
	}

	onBattleStarted(handler: (battle: Battle) => void): void {
		this.battleStarted = handler;
	}

	onReconnected(handler: () => void): void {
		this.reconnected = handler;
	}
}

let hub: FakeHub;

/** A battle that is followed on the hub and stands where it was loaded. */
async function followed(initial: Battle): Promise<LiveBattle> {
	hub.watch.mockResolvedValueOnce(initial);
	const live = new LiveBattle(initial);
	await live.follow();

	return live;
}

function loggedRounds(live: LiveBattle): number[] {
	return live.rounds.map((played) => played.round);
}

beforeEach(() => {
	vi.resetAllMocks();
	hub = new FakeHub();
	vi.mocked(connectToBattleHub).mockResolvedValue(hub);
});

describe('LiveBattle.follow', () => {
	it('starts from the state the hub answers with', async () => {
		hub.watch.mockResolvedValue(battle(3));
		const live = new LiveBattle(battle(1));
		expect(live.feed).toBe('connecting');

		await live.follow();

		expect(hub.watch).toHaveBeenCalledWith('b-1');
		expect(live.battle.round).toBe(3);
		expect(live.feed).toBe('live');
	});

	it('does not connect for a completed battle', async () => {
		const live = new LiveBattle(battle(5, { status: 'Completed', winnerId: PLAYER }));

		await live.follow();

		expect(connectToBattleHub).not.toHaveBeenCalled();
		expect(live.feed).toBe('live');
	});

	it('is offline when the hub cannot be reached', async () => {
		vi.mocked(connectToBattleHub).mockRejectedValue(new Error('refused'));
		const live = new LiveBattle(battle(1));

		await live.follow();

		expect(live.feed).toBe('offline');
		expect(live.battle.round).toBe(1);
	});

	it('is offline when the hub does not hand out the battle', async () => {
		hub.watch.mockRejectedValue(new Error('not found'));
		const live = new LiveBattle(battle(1));

		await live.follow();

		expect(live.feed).toBe('offline');
	});

	it('closes a connection that opens only after the page was left', async () => {
		const live = new LiveBattle(battle(1));
		const following = live.follow();

		await live.dispose();
		await following;

		expect(hub.stop).toHaveBeenCalledOnce();
		expect(hub.watch).not.toHaveBeenCalled();
	});

	it('closes the connection when the page is left', async () => {
		const live = await followed(battle(1));

		await live.dispose();

		expect(hub.stop).toHaveBeenCalledOnce();
	});

	it('closes the connection once watch reports a completed battle', async () => {
		hub.watch.mockResolvedValueOnce(battle(3, { status: 'Completed', winnerId: PLAYER }));
		const live = new LiveBattle(battle(1));

		await live.follow();

		expect(live.battle.status).toBe('Completed');
		expect(live.feed).toBe('live');
		expect(hub.stop).toHaveBeenCalledOnce();
	});

	it('ignores a failed watch when the page was left while resyncing', async () => {
		let failWatch!: (error: Error) => void;
		hub.watch.mockReturnValueOnce(
			new Promise((_, reject) => {
				failWatch = reject;
			})
		);
		const live = new LiveBattle(battle(1));
		const following = live.follow();
		await vi.waitFor(() => expect(hub.watch).toHaveBeenCalledOnce());

		await live.dispose();
		failWatch(new Error('stopped'));
		await following;

		expect(live.feed).toBe('connecting');
	});
});

describe('LiveBattle on a round delta', () => {
	it('applies the round it waits for and logs it', async () => {
		const live = await followed(battle(1));

		hub.roundResolved(delta(1));

		expect(live.battle.round).toBe(2);
		expect(live.battle.combatants[1].hitPoints).toBe(20);
		expect(live.rounds).toEqual([{ round: 1, events: [HIT] }]);
	});

	it('reloads the state when rounds in between are missing', async () => {
		const live = await followed(battle(1));
		hub.watch.mockResolvedValueOnce(battle(4));

		hub.roundResolved(delta(3));

		await vi.waitFor(() => expect(live.battle.round).toBe(4));
		expect(loggedRounds(live)).toEqual([3]);
	});

	it('logs a round that comes twice only once', async () => {
		const live = await followed(battle(1));

		hub.roundResolved(delta(1));
		hub.roundResolved(delta(1));

		expect(live.battle.round).toBe(2);
		expect(loggedRounds(live)).toEqual([1]);
	});

	it('logs a round whose result the answer to the move brought first', async () => {
		const live = await followed(battle(1));
		const answer = battle(2, { turnDeadline: '2026-12-26T20:00:00.000Z' });
		vi.mocked(submitMove).mockResolvedValue(answer);
		await live.act(PLAYER, STRIKE);

		hub.roundResolved(delta(1));

		expect(live.battle).toEqual(answer);
		expect(loggedRounds(live)).toEqual([1]);
	});

	it('ignores a round of another battle', async () => {
		const live = await followed(battle(1));

		hub.roundResolved(delta(1, { battleId: 'b-2' }));

		expect(live.battle.round).toBe(1);
		expect(live.rounds).toEqual([]);
	});

	it('logs nothing when an open battle ends because nobody joined', async () => {
		const live = await followed(battle(0, { status: 'WaitingForPlayers' }));

		hub.roundResolved(delta(0, { status: 'Completed', events: [] }));

		expect(live.battle.status).toBe('Completed');
		expect(live.rounds).toEqual([]);
	});

	it('closes the connection once the final round delta arrives', async () => {
		const live = await followed(battle(1));

		hub.roundResolved(delta(1, { status: 'Completed', winnerId: PLAYER }));

		expect(live.battle.status).toBe('Completed');
		expect(hub.stop).toHaveBeenCalledOnce();
	});

	it('waits for the final round delta before closing when act finishes first', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockResolvedValue(battle(1, { status: 'Completed', winnerId: PLAYER }));

		await live.act(PLAYER, STRIKE);

		expect(live.battle.status).toBe('Completed');
		expect(hub.stop).not.toHaveBeenCalled();

		hub.roundResolved(delta(1, { status: 'Completed', winnerId: PLAYER }));

		expect(loggedRounds(live)).toEqual([1]);
		expect(hub.stop).toHaveBeenCalledOnce();
	});

	it('ignores round deltas and battle-started events after disposal', async () => {
		const live = await followed(battle(0, { status: 'WaitingForPlayers' }));
		await live.dispose();

		hub.battleStarted(battle(1));
		hub.roundResolved(delta(1));

		expect(live.battle.status).toBe('WaitingForPlayers');
		expect(live.rounds).toEqual([]);
	});
});

describe('LiveBattle on the hub', () => {
	it('starts an open battle once an opponent joined', async () => {
		const live = await followed(battle(0, { status: 'WaitingForPlayers' }));

		hub.battleStarted(battle(1));

		expect([live.battle.status, live.battle.round]).toEqual(['InProgress', 1]);
	});

	it('watches again after a reconnect and catches up on missed rounds', async () => {
		const live = await followed(battle(1));
		hub.watch.mockResolvedValueOnce(battle(4));

		hub.reconnected();

		await vi.waitFor(() => expect(live.battle.round).toBe(4));
		expect(hub.watch).toHaveBeenCalledTimes(2);
		expect(live.feed).toBe('live');
	});

	it('is offline when the battle cannot be watched again, and live once it can', async () => {
		const live = await followed(battle(2));
		hub.watch.mockRejectedValueOnce(new Error('gone'));
		hub.reconnected();
		await vi.waitFor(() => expect(live.feed).toBe('offline'));
		expect(live.battle.round).toBe(2);

		hub.watch.mockResolvedValueOnce(battle(3));
		hub.reconnected();

		await vi.waitFor(() => expect(live.feed).toBe('live'));
		expect(live.battle.round).toBe(3);
	});
});

describe('LiveBattle.act', () => {
	it('waits for the other side once the move is in', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockResolvedValue(battle(1));

		const acting = live.act(PLAYER, STRIKE);
		expect(live.submitting).toBe(true);

		expect(await acting).toBe(true);
		expect(submitMove).toHaveBeenCalledWith('b-1', PLAYER, STRIKE);
		expect(live.submitting).toBe(false);
		expect(live.moved).toBe(true);

		hub.roundResolved(delta(1));
		expect(live.moved).toBe(false);
	});

	it('does not fall back to an answer older than a round already seen', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockImplementation(async () => {
			hub.roundResolved(delta(1));
			return battle(1);
		});

		await live.act(PLAYER, STRIKE);

		expect(live.battle.round).toBe(2);
		expect(live.moved).toBe(false);
	});

	it('takes a 409 in the same round as a move that is already in', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockRejectedValue(new ArenaApiError('already acted', 409));
		hub.watch.mockResolvedValueOnce(battle(1));

		expect(await live.act(PLAYER, STRIKE)).toBe(false);

		await vi.waitFor(() => expect(hub.watch).toHaveBeenCalledTimes(2));
		expect(live.moved).toBe(true);
		expect(live.failure).toBeNull();
	});

	it('catches up after a 409 because the battle has moved on', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockRejectedValue(new ArenaApiError('too late', 409));
		hub.watch.mockResolvedValueOnce(battle(2));

		await live.act(PLAYER, STRIKE);

		await vi.waitFor(() => expect(live.battle.round).toBe(2));
		expect(live.moved).toBe(false);
		expect(live.failure).toBeNull();
	});

	it('catches up over HTTP after a 409 while there is no connection', async () => {
		vi.mocked(connectToBattleHub).mockRejectedValue(new Error('refused'));
		const live = new LiveBattle(battle(1));
		await live.follow();
		vi.mocked(submitMove).mockRejectedValue(new ArenaApiError('too late', 409));
		vi.mocked(findBattle).mockResolvedValue(battle(2));

		await live.act(PLAYER, STRIKE);

		await vi.waitFor(() => expect(live.battle.round).toBe(2));
		expect(live.feed).toBe('offline');
	});

	it('says why a move was refused, until the next one', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockRejectedValueOnce(new ArenaApiError('On cooldown.', 400));

		expect(await live.act(PLAYER, STRIKE)).toBe(false);
		expect(live.failure).toBe('On cooldown.');
		expect([live.moved, live.submitting]).toEqual([false, false]);

		vi.mocked(submitMove).mockResolvedValueOnce(battle(2));
		expect(await live.act(PLAYER, STRIKE)).toBe(true);
		expect(live.failure).toBeNull();
	});

	it('has words for a failure that is not an answer of the API', async () => {
		const live = await followed(battle(1));
		vi.mocked(submitMove).mockRejectedValue(new TypeError('x is undefined'));

		await live.act(PLAYER, STRIKE);

		expect(live.failure).toBe('The move could not be sent.');
	});

	it('ignores a second move while one is already in flight', async () => {
		const live = await followed(battle(1));
		let finish!: (value: Battle) => void;
		vi.mocked(submitMove).mockReturnValueOnce(
			new Promise((resolve) => {
				finish = resolve;
			})
		);

		const first = live.act(PLAYER, STRIKE);
		const second = await live.act(PLAYER, STRIKE);

		expect(second).toBe(false);
		expect(submitMove).toHaveBeenCalledOnce();
		expect(live.submitting).toBe(true);

		finish(battle(2));
		expect(await first).toBe(true);
		expect(live.submitting).toBe(false);
	});

	it('does not watch the stopped hub after a 409 on a disposed battle', async () => {
		const live = await followed(battle(1));
		let failMove!: (error: unknown) => void;
		vi.mocked(submitMove).mockReturnValueOnce(
			new Promise((_, reject) => {
				failMove = reject;
			})
		);

		const acting = live.act(PLAYER, STRIKE);
		await live.dispose();
		failMove(new ArenaApiError('too late', 409));

		expect(await acting).toBe(false);
		expect(hub.watch).toHaveBeenCalledOnce();
		expect(findBattle).not.toHaveBeenCalled();
	});
});

describe('LiveBattle.seatBot', () => {
	const open = battle(0, { status: 'WaitingForPlayers' });

	it('starts the battle on the chosen difficulty', async () => {
		const live = await followed(open);
		vi.mocked(seatBot).mockResolvedValue(battle(1, { difficulty: 'Easy' }));

		expect(await live.seatBot('Easy')).toBe(true);

		expect(seatBot).toHaveBeenCalledWith('b-1', 'Easy');
		expect([live.battle.status, live.battle.difficulty]).toEqual(['InProgress', 'Easy']);
		expect(live.submitting).toBe(false);
	});

	it('shows the battle with the human who was faster', async () => {
		const live = await followed(open);
		vi.mocked(seatBot).mockRejectedValue(new ArenaApiError('seat taken', 409));
		hub.watch.mockResolvedValueOnce(battle(1));

		expect(await live.seatBot('Normal')).toBe(false);

		await vi.waitFor(() => expect(live.battle.status).toBe('InProgress'));
		expect(live.failure).toBeNull();
	});

	it('says why the bot could not be brought in', async () => {
		const live = await followed(open);
		vi.mocked(seatBot).mockRejectedValue(
			new ArenaApiError('The arena cannot be reached right now.', undefined)
		);

		expect(await live.seatBot('Normal')).toBe(false);

		expect(live.failure).toBe('The arena cannot be reached right now.');
		expect(live.battle.status).toBe('WaitingForPlayers');
	});

	it('ignores a second seatBot call while one is already in flight', async () => {
		const live = await followed(open);
		let finish!: (value: Battle) => void;
		vi.mocked(seatBot).mockReturnValueOnce(
			new Promise((resolve) => {
				finish = resolve;
			})
		);

		const first = live.seatBot('Normal');
		const second = await live.seatBot('Easy');

		expect(second).toBe(false);
		expect(seatBot).toHaveBeenCalledOnce();
		expect(live.submitting).toBe(true);

		finish(battle(1));
		expect(await first).toBe(true);
		expect(live.submitting).toBe(false);
	});
});
