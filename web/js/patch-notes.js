/** Which of an update's changes its window lists, and how many are left to the changelog. */

/** Past this many lines, the rest is a count. */
export const MAX_NOTE_LINES = 12;

/** How a release page and Notes.cs end a list they cut short. Not a change: the count of the ones left out. */
const AND_MORE = /^\.\.\.and (\d+) more$/;

/** The versions with only the lines that fit, newest first, and how many changes were left out of them all. */
export function shortNotes(notes, max = MAX_NOTE_LINES) {
  const shown = [];
  let left = max;
  let more = 0;
  for (const n of notes ?? []) {
    const changes = [];
    for (const line of n.highlights) {
      const cut = AND_MORE.exec(line);
      if (cut) more += Number(cut[1]);
      else changes.push(line);
    }
    const highlights = changes.slice(0, left);
    left -= highlights.length;
    more += changes.length - highlights.length;
    if (highlights.length > 0 || n.important) shown.push({ ...n, highlights });
  }
  return { shown, more };
}
