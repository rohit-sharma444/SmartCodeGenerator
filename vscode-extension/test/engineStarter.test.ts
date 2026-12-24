// vscode-extension/test/engineStarter.test.ts
import { test } from 'node:test';
import assert from 'node:assert';
import { EngineStarter } from '../src/engineStarter';
import type { BuildResult } from '../src/engineLauncher';

const OK: BuildResult = { ok: true, message: 'built' };
const FAILED: BuildResult = { ok: false, message: 'error CS1002' };

/** A starter whose builds finish when the test says so, and a log of what it did. */
function make() {
  const log: string[] = [];
  const finish: ((r: BuildResult) => void)[] = [];
  const starter = new EngineStarter({
    build: (root) => {
      log.push(`build ${root}`);
      return new Promise((resolve) => finish.push(resolve));
    },
    start: () => log.push('start'),
    restart: () => log.push('restart'),
    onBuilding: () => {},
    onBuildFailed: (message) => log.push(`failed ${message}`),
  });
  return { starter, log, finish };
}

test('a restart while the build runs does not launch the old engine', async () => {
  // The old DLL would run, and hold the file the build is about to write.
  const { starter, log, finish } = make();
  const started = starter.start('a');

  assert.strictEqual(starter.restart('a'), 'already-starting');
  assert.deepStrictEqual(log, ['build a']);

  finish[0](OK);
  await started;
  assert.deepStrictEqual(log, ['build a', 'start']);
  assert.strictEqual(starter.building, false);
});

test('a restart after a failed build builds again', async () => {
  const { starter, log, finish } = make();
  const started = starter.start('a');
  finish[0](FAILED);
  await started;

  assert.strictEqual(starter.restart('a'), 'rebuilding');
  assert.strictEqual(starter.building, true);
  assert.deepStrictEqual(log, ['build a', 'failed error CS1002', 'build a']);
});

test('a restart after a good build is only a new process', async () => {
  const { starter, log, finish } = make();
  const started = starter.start('a');
  finish[0](OK);
  await started;

  assert.strictEqual(starter.restart('a'), 'restarted');
  assert.deepStrictEqual(log, ['build a', 'start', 'restart']);
});

test('a build that another checkout replaced starts nothing', async () => {
  const { starter, log, finish } = make();
  const first = starter.start('a');
  const second = starter.start('b');

  finish[0](OK);
  await first;
  assert.strictEqual(starter.building, true, 'b is still building');
  assert.deepStrictEqual(log, ['build a', 'build b']);

  finish[1](OK);
  await second;
  assert.deepStrictEqual(log, ['build a', 'build b', 'start']);
});

test('a build that finishes after the extension closed starts nothing', async () => {
  const { starter, log, finish } = make();
  const started = starter.start('a');
  starter.cancel();
  finish[0](OK);
  await started;

  assert.deepStrictEqual(log, ['build a']);
});
