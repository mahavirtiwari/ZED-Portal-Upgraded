import cases from './hindiRoman.cases.json';
import { hasHindi, romanizeHindi } from '../src/speech/hindiRoman';

describe('Hindi in English letters', () => {
  // The same cases run on the API's copy (Zed.Main.MobileApi.Tests/HindiRomanTests.cs).
  it.each(Object.entries(cases))('%s', (hindi, roman) => {
    expect(romanizeHindi(hindi)).toBe(roman);
  });

  it('leaves no Hindi letter in any word, also in broken or rare spellings', () => {
    for (let code = 0x0900; code <= 0x097f; code++) {
      const ch = String.fromCharCode(code);
      for (const text of [ch, `क${ch}`, `${ch}क`, `अ${ch}म ${ch}`]) expect(hasHindi(romanizeHindi(text))).toBe(false);
    }
  });
});
