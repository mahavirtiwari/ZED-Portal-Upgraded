import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

/** The emoji rule and the Hindi spelling are the apps' own files, copied: the website and the apps must not drift apart. */
const web = new URL('../projects/main/src/app/text-boxes/', import.meta.url);
const apps = new URL('../../mobile/packages/shared/src/', import.meta.url);
const read = (base, file) => readFileSync(new URL(file, base), 'utf8').replace(/\r\n/g, '\n');

for (const file of ['forms/noEmoji.ts', 'speech/hindiRoman.ts', 'speech/hindiWords.json'])
  test(`${file}: the website's copy is the same as the apps'`, () => {
    assert.equal(read(web, file.split('/')[1]), read(apps, file));
  });
