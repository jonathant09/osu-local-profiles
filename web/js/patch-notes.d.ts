export interface PatchNotes {
  version: string;
  important?: boolean;
  highlights: string[];
}

export const MAX_NOTE_LINES: number;
export function shortNotes(notes: PatchNotes[] | null | undefined, max?: number): { shown: PatchNotes[]; more: number };
