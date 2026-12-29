// 2026-12-30 (old-versus-new rule 46): "all text boxes" drop emoji. Every box of the apps and their packages is ZedTextInput, and
// the emoji made of several characters leave nothing behind.
import fs from 'fs';
import path from 'path';
import React from 'react';
import { TextInput } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { hasEmoji, stripEmoji } from '../src/forms/noEmoji';
import { UiHost, useUi, type Ui } from '../src/ui/UiHost';

const MOBILE = path.resolve(__dirname, '../../..');

function sources(dir: string): string[] {
  return fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => {
    if (['node_modules', '__tests__', 'android', 'assets'].includes(e.name)) return [];
    const full = path.join(dir, e.name);
    return e.isDirectory() ? sources(full) : /\.(tsx?|jsx?)$/.test(e.name) ? [full] : [];
  });
}

describe('no text box is left out', () => {
  it("only ZedTextInput uses React Native's own TextInput, in every app and package", () => {
    const files = [...sources(path.join(MOBILE, 'apps')), ...sources(path.join(MOBILE, 'packages'))];
    expect(files.length).toBeGreaterThan(200);
    const raw = files.filter(f => {
      const text = fs.readFileSync(f, 'utf8');
      const imported = [...text.matchAll(/import\s+(?!type\b)[^;]*?from\s+['"]react-native['"]/g)].some(m => /\bTextInput\b/.test(m[0]));
      return imported || /<(?:RN|ReactNative|Animated)\.TextInput\b|\bAlert\.prompt\(/.test(text);
    });
    expect(raw.map(f => path.basename(f)).filter(f => f !== '.eslintrc.js')).toEqual(['ZedTextInput.tsx']);
  });

  it('the search box of the multi-choice list drops them too', async () => {
    let ui!: Ui;
    function Grab() {
      ui = useUi();
      return null;
    }
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <SafeAreaProvider initialMetrics={{ frame: { x: 0, y: 0, width: 360, height: 760 }, insets: { top: 0, left: 0, right: 0, bottom: 0 } }}>
          <UiHost>
            <Grab />
          </UiHost>
        </SafeAreaProvider>,
      );
    });
    act(() => void ui.pickMany('Countries', ['India', 'Nepal', 'Bhutan', 'Oman', 'Qatar', 'Japan', 'Kenya', 'Ghana', 'Italy'], []));
    const box = () => r.root.findByType(TextInput);
    act(() => box().props.onChangeText('🇮🇳Ind👍'));
    expect(box().props.value).toBe('Ind');
    act(() => r.unmount());
  });
});

describe('joined, flag and skin-tone emoji leave nothing behind', () => {
  it.each([
    '👨‍👩‍👧‍👦', '👩🏽‍💻', '👩🏿‍🤝‍👨🏻', '🏳️‍🌈', '🏴‍☠️', '🧑🏾‍⚕️', '👁️‍🗨️', '❤️‍🔥', '⛓️‍💥', '🏃🏽‍♀️‍➡️', '🐦‍⬛', '🙂‍↔️', '🙂‍↕️',
    '🇮🇳', '🇮🇳🇳🇵', '🏴󠁧󠁢󠁷󠁬󠁳󠁿', '👋🏻👋🏼👋🏽👋🏾👋🏿', '☝🏽', '✍🏿', '🫱🏼‍🫲🏿',
  ])('%s', emoji => {
    expect(stripEmoji(emoji)).toBe('');
    expect(stripEmoji(`a${emoji}b`)).toBe('ab');
    expect(hasEmoji(emoji)).toBe(true);
  });

  it('a keycap keeps its plain digit, # or *', () => {
    expect(stripEmoji('1️⃣ #️⃣ *️⃣')).toBe('1 # *');
  });
});

it.each([
  'Smt. Lakshmi D’Souza & Śrī Iyer, M/s A.K. Müller-Żak',
  '₹ 5,000 – 25 °C ± 2 — 10 m² × 3 m³ ÷ 2 = ½ µm',
  '“double” ‘single’ "plain" … • § © ® ™ № ↔ → ✓',
  'Line 1\nLine 2\r\n\tLine 3',
  '0123456789 #7 *A* (50%) + - _ / \\ @ & !?',
])('normal text is untouched: %j', text => {
  expect(stripEmoji(text)).toBe(text);
  expect(hasEmoji(text)).toBe(false);
});
