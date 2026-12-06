const test = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { runInNewContext } = require('node:vm');
const { join } = require('node:path');
const { randomUUID } = require('node:crypto');

function handlerFor(pool) {
  const routes = new Map();
  const router = { get: (route, fn) => routes.set(route, fn), post() {}, put() {}, patch() {}, delete() {} };
  runInNewContext(readFileSync(join(__dirname, 'users.js'), 'utf8'), {
    module: { exports: {} },
    require(name) {
      if (name === 'express') return { Router: () => router };
      if (name === '../../config/database') return pool;
      if (name === '../../config/config') return { calcServer: { baseUrl: 'http://localhost:8081' } };
      if (name === '../../utils/userLadderPass') return { LADDER_PASS_COLUMNS: [] };
      return {};
    },
    console: { error() {} },
  });
  return async (query) => {
    const res = {
      statusCode: 200,
      status(code) { this.statusCode = code; return this; },
      json(body) { this.body = body; },
    };
    await routes.get('/disconnect-scores')({ query }, res);
    return res;
  };
}

test('bounds requested pages and reports query failures', async () => {
  const invoke = handlerFor({
    async query(_sql, parameters) {
      assert.deepEqual(Array.from(parameters), [1, 100]);
      return { rows: [{ items: [], total: 0, page: 1 }] };
    },
  });
  const response = await invoke({ page: '1e40', limit: '500' });
  assert.equal(response.body.data.limit, 100);
  const unavailable = handlerFor({ async query() { throw new Error('offline'); } });
  assert.equal((await unavailable({})).statusCode, 503);
});

test('PostgreSQL lists strictly negative scores across every page', {
  skip: !process.env.RATING_TEST_DATABASE_URL,
}, async () => {
  const { Client } = require('pg');
  const client = new Client({ connectionString: process.env.RATING_TEST_DATABASE_URL });
  await client.connect();
  try {
    await client.query('BEGIN');
    const schema = 'disconnect_test_' + randomUUID().replace(/-/g, '');
    await client.query('CREATE SCHEMA ' + schema);
    await client.query('SET LOCAL search_path TO ' + schema);
    await client.query(`
      CREATE TABLE users (user_id BIGINT, username TEXT);
      CREATE TABLE player_reliability_scores (user_id BIGINT, score BIGINT,
        completed_games BIGINT, automatic_discards BIGINT, updated_at TIMESTAMPTZ);
      INSERT INTO users SELECT n, 'player ' || n FROM unnest(ARRAY[91, 101, 102, 103, 104, 105]) n;
      INSERT INTO player_reliability_scores VALUES
        (101, 300, 1, 0, now()), (102, 0, 1, 0, now()),
        (91, -100, 2, 50, now()), (103, -100, 2, 50, now()),
        (104, -500, 2, 90, now()), (105, -100, 2, 50, now());
    `);
    const invoke = handlerFor(client);
    const first = (await invoke({ page: '1', limit: '3' })).body.data;
    assert.equal(first.total, 4);
    assert.deepEqual(first.items.map((item) => item.user_id), ['104', '91', '103']);
    const last = (await invoke({ page: '99', limit: '3' })).body.data;
    assert.equal(last.page, 2);
    assert.deepEqual(last.items.map((item) => item.user_id), ['105']);
    await client.query('UPDATE player_reliability_scores SET score = 0');
    const empty = (await invoke({ page: '9' })).body.data;
    assert.equal(empty.page, 1);
    assert.deepEqual(empty.items, []);
  } finally {
    await client.end();
  }
});
