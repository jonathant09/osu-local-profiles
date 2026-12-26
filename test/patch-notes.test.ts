import { test } from 'node:test';
import assert from 'node:assert/strict';
import { shortNotes } from '../web/js/patch-notes.js';

const version = (v: string, n: number, extra: string[] = [], important = false) => ({
  version: v,
  important,
  highlights: [...Array.from({ length: n }, (_, i) => `${v} change ${i + 1}`), ...extra],
});

test('a long release shows its first lines and counts the rest', () => {
  const { shown, more } = shortNotes([version('1.40.0', 23)], 12);
  assert.equal(shown[0]?.highlights.length, 12);
  assert.equal(more, 11);
});

test('one that fits leaves nothing out', () => {
  assert.equal(shortNotes([version('1.40.0', 12)], 12).more, 0);
  assert.deepEqual(shortNotes(undefined), { shown: [], more: 0 });
});

test("a list cut short on its release page adds that page's count, and does not list it", () => {
  const { shown, more } = shortNotes([version('1.40.0', 8, ['...and 15 more']), version('1.39.0', 6)], 12);
  assert.deepEqual(shown.map((n) => n.highlights.length), [8, 4]);
  assert.equal(more, 17);
});

test('a version with no room left is counted, and named only when it is important', () => {
  const { shown, more } = shortNotes([version('1.40.0', 12), version('1.39.0', 3), version('1.38.0', 2, [], true)], 12);
  assert.deepEqual(shown.map((n) => n.version), ['1.40.0', '1.38.0']);
  assert.equal(more, 5);
});
