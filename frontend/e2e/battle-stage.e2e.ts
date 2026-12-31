import { expect, test, type Page } from '@playwright/test';

// The battle stage on a phone, against a running frontend and
// AppHost: 3 against 3 fits one screen, the strike button in reach.

test.use({ viewport: { width: 390, height: 660 } });

/** Fields a team of three against the bot in Volcano, with a nickname of its own. */
async function fightTheBot(page: Page): Promise<void> {
	// A name of its own per run; the solo path tests choosing one.
	const nickname = `e2e-phone-${Date.now()}`;
	await page
		.context()
		.addInitScript((name) => localStorage.setItem('arena.nickname', name), nickname);

	// Network idle: the page is hydrated and its controls react.
	await page.goto('/arenas/volcano', { waitUntil: 'networkidle' });
	for (const speciesId of ['ember-fox', 'lava-crab', 'frost-owl']) {
		await page.getByTestId(`species-${speciesId}`).getByRole('button', { name: /Add/ }).click();
	}
	await expect(page.getByTestId('team-member')).toHaveCount(3);
	await page.getByRole('button', { name: 'Fight the bot' }).click();

	// The bot fields as many monsters as the player.
	await expect(page).toHaveURL(/\/battles\/[0-9a-f-]{36}$/);
	await expect(page.getByTestId('home-side').getByTestId('combatant')).toHaveCount(3);
	await expect(page.getByTestId('away-side').getByTestId('combatant')).toHaveCount(3);
}

/** The hit points the stage shows of every monster, in the stage's order. */
function shownHitPoints(page: Page): Promise<string[]> {
	return page
		.getByTestId('combatant')
		.evaluateAll((monsters) =>
			monsters.map(
				(monster) =>
					monster.querySelector('[role=meter]')?.getAttribute('aria-valuenow') ?? 'defeated'
			)
		);
}

test('on a phone, a 3-vs-3 battle shows the stage, the abilities and the strike button at once', async ({
	page
}) => {
	await fightTheBot(page);

	const stage = page.getByTestId('stage');
	const abilities = page.getByRole('list', { name: 'Abilities' });
	const strike = page.getByTestId('strike');
	await expect(strike).toBeVisible();

	// All of it without scrolling.
	expect(await page.evaluate(() => window.scrollY)).toBe(0);
	await expect(stage).toBeInViewport({ ratio: 1 });
	await expect(abilities).toBeInViewport({ ratio: 1 });
	await expect(strike).toBeInViewport({ ratio: 1 });

	// The strike section sticks to the bottom; it must not cover the abilities.
	const listBottom = await abilities.evaluate((list) => list.getBoundingClientRect().bottom);
	const strikeTop = await page
		.locator('section', { has: strike })
		.evaluate((section) => section.getBoundingClientRect().top);
	expect(listBottom).toBeLessThanOrEqual(strikeTop);
});

test.describe('on a narrow phone', () => {
	test.use({ viewport: { width: 360, height: 800 } });

	test('the arena monster picker fits without horizontal scrolling', async ({ page }) => {
		const nickname = `e2e-narrow-${Date.now()}`;
		await page
			.context()
			.addInitScript((name) => localStorage.setItem('arena.nickname', name), nickname);

		await page.goto('/arenas/volcano', { waitUntil: 'networkidle' });

		expect(
			await page.evaluate(
				() => document.documentElement.scrollWidth <= document.documentElement.clientWidth
			)
		).toBe(true);

		const first = page.getByTestId('species-ember-fox');
		const second = page.getByTestId('species-frost-owl');
		const firstRect = await first.evaluate((element) => element.getBoundingClientRect());
		const secondRect = await second.evaluate((element) => element.getBoundingClientRect());
		expect(secondRect.top).toBeGreaterThan(firstRect.top);

		// All four stat bars stay inside the viewport width.
		const statsRight = await first
			.locator('dl')
			.evaluate((element) => element.getBoundingClientRect().right);
		expect(statsRight).toBeLessThanOrEqual(360);
	});
});

test.describe('on a phone on its side', () => {
	test.use({ viewport: { width: 844, height: 390 } });

	test('the controls stand beside the stage, and all of it fits the screen', async ({ page }) => {
		const nickname = `e2e-land-${Date.now()}`;
		await page
			.context()
			.addInitScript((name) => localStorage.setItem('arena.nickname', name), nickname);

		await page.goto('/arenas/volcano', { waitUntil: 'networkidle' });
		// On a phone on its side the monster picker stays one column with no horizontal scroll.
		expect(
			await page.evaluate(
				() => document.documentElement.scrollWidth <= document.documentElement.clientWidth
			)
		).toBe(true);
		const firstTop = await page
			.getByTestId('species-ember-fox')
			.evaluate((element) => element.getBoundingClientRect().top);
		const secondTop = await page
			.getByTestId('species-frost-owl')
			.evaluate((element) => element.getBoundingClientRect().top);
		expect(secondTop).toBeGreaterThan(firstTop);

		await fightTheBot(page);

		const stage = page.getByTestId('stage');
		const abilities = page.getByRole('list', { name: 'Abilities' });
		const strike = page.getByTestId('strike');
		await expect(strike).toBeVisible();

		// The header gives way; nothing needs scrolling.
		await expect(page.getByRole('banner')).toBeHidden();
		await expect(stage).toBeInViewport({ ratio: 1 });
		await expect(abilities).toBeInViewport({ ratio: 1 });
		await expect(strike).toBeInViewport({ ratio: 1 });

		// Beside, not over the stage.
		const stageRight = await stage.evaluate((element) => element.getBoundingClientRect().right);
		const strikeLeft = await strike.evaluate((element) => element.getBoundingClientRect().left);
		expect(stageRight).toBeLessThanOrEqual(strikeLeft);
	});
});

test.describe('on a desktop monitor', () => {
	test.use({ viewport: { width: 1440, height: 900 } });

	test('the arena places the team dock beside the monsters, and the battle shows controls and log beside the stage', async ({
		page
	}) => {
		const nickname = `e2e-desktop-${Date.now()}`;
		await page
			.context()
			.addInitScript((name) => localStorage.setItem('arena.nickname', name), nickname);

		await page.goto('/arenas/volcano', { waitUntil: 'networkidle' });
		const speciesList = page.getByTestId('species-ember-fox');
		const dock = page.getByTestId('team-dock');
		await expect(dock).toBeVisible();

		const speciesRect = await speciesList.evaluate((element) => element.getBoundingClientRect());
		const dockRect = await dock.evaluate((element) => element.getBoundingClientRect());
		expect(speciesRect.right).toBeLessThanOrEqual(dockRect.left);
		expect(Math.abs(speciesRect.top - dockRect.top)).toBeLessThanOrEqual(1);

		for (const speciesId of ['ember-fox', 'lava-crab', 'frost-owl']) {
			await page.getByTestId(`species-${speciesId}`).getByRole('button', { name: /Add/ }).click();
		}
		await page.getByRole('button', { name: 'Fight the bot' }).click();
		await expect(page).toHaveURL(/\/battles\/[0-9a-f-]{36}$/);

		const stage = page.getByTestId('stage');
		const abilities = page.getByRole('list', { name: 'Abilities' });
		const strike = page.getByTestId('strike');
		await expect(strike).toBeVisible();

		// Header stays visible; stage, abilities and strike fit at once.
		await expect(page.getByRole('banner')).toBeVisible();
		expect(await page.evaluate(() => window.scrollY)).toBe(0);
		await expect(stage).toBeInViewport({ ratio: 1 });
		await expect(abilities).toBeInViewport({ ratio: 1 });
		await expect(strike).toBeInViewport({ ratio: 1 });

		const stageRight = await stage.evaluate((element) => element.getBoundingClientRect().right);
		const strikeLeft = await strike.evaluate((element) => element.getBoundingClientRect().left);
		expect(stageRight).toBeLessThanOrEqual(strikeLeft);

		// On desktop the battle log opens right beside the stage.
		await strike.click();
		await expect(page.getByTestId('round')).toHaveText('Round 2');
		const log = page.getByTestId('battle-log');
		await expect(log).toBeVisible();
		const logLeft = await log.evaluate((element) => element.getBoundingClientRect().left);
		expect(stageRight).toBeLessThanOrEqual(logLeft);
	});
});

test('a round played out on the stage ends where the battle stands', async ({ page }) => {
	await fightTheBot(page);

	await page.getByTestId('strike').click();
	await expect(page.getByTestId('round')).toHaveText('Round 2');

	// A second view of the battle shows its state as it is, nothing played.
	const settled = await page.context().newPage();
	await settled.goto(page.url(), { waitUntil: 'networkidle' });
	await expect(settled.getByTestId('round')).toHaveText('Round 2');

	await expect.poll(() => shownHitPoints(page)).toEqual(await shownHitPoints(settled));
});

test('on a phone, the battle log stays folded while the battle runs, and a tap opens it', async ({
	page
}) => {
	await fightTheBot(page);

	await page.getByTestId('strike').click();
	await expect(page.getByTestId('round')).toHaveText('Round 2');

	const log = page.getByTestId('battle-log');
	await expect(page.getByTestId('battle-log-panel')).toContainText('1 round');
	await expect(log).toBeHidden();

	await page.getByText('Battle log').click();
	await expect(log).toBeVisible();
});
