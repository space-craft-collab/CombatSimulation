import { describe, expect, it, vi } from 'vitest';

vi.mock('$app/env', () => ({ building: false }));

const { variables } = await import('./env');

function validatePublicUrl(value: string | undefined) {
	return variables.PUBLIC_API_URL.schema['~standard'].validate(value);
}

describe('env base URL validation', () => {
	it.each([
		[' http://localhost:5000 ', 'http://localhost:5000'],
		['HTTP://API.EXAMPLE.COM/', 'http://api.example.com'],
		['https://api.example.com:443/api/', 'https://api.example.com/api'],
		['http://api.example.com:80', 'http://api.example.com']
	])('normalizes %j to %j so prefix checks match WHATWG URLs', (input, expected) => {
		expect(validatePublicUrl(input)).toEqual({ value: expected });
	});

	it.each(['http://localhost:5000?foo=1', 'http://localhost:5000#section', 'ftp://localhost:5000'])(
		'rejects %j as a base URL',
		(input) => {
			expect(validatePublicUrl(input)).toHaveProperty('issues');
		}
	);
});
