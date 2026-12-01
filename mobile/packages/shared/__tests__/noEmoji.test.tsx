import React, { useState } from 'react';
import { TextInput } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { checkAnswer, validateForm, type FormDefinition, type FormField } from '../src/forms/appForms';
import { rowErrors } from '../src/forms/basicInfoForm';
import { EMOJI_NOT_ALLOWED, hasEmoji, stripEmoji, stripEmojiDeep } from '../src/forms/noEmoji';
import { HttpClient } from '../src/api/http';
import { ZedTextInput } from '../src/ui/components/ZedTextInput';

describe('stripEmoji (2026-12-01: no emoji in any text box)', () => {
  it.each([
    ['Lock 🔐', 'Lock '],
    ['🖤', ''],
    ['ok👍🏽done', 'okdone'], // skin tone
    ['family 👨‍👩‍👧 here', 'family  here'], // ZWJ sequence
    ['India 🇮🇳', 'India '], // regional-indicator flag
    ['1️⃣ first', '1 first'], // keycap: FE0F and U+20E3 go
    ['❤️ love', ' love'], // BMP pictograph + FE0F
    ['☀ ☎ ✔ ⭐ ⌛', '    '],
    ['🏴󠁧󠁢󠁥󠁮󠁧󠁿 flag', ' flag'], // tag sequence
    ['🃏🀄', ''],
  ])('drops emoji from %j', (input, expected) => {
    expect(stripEmoji(input)).toBe(expected);
    expect(hasEmoji(input)).toBe(true);
  });

  it.each([
    'नमस्ते, यह परीक्षण है।',
    'क्‍ष', // Devanagari with a ZWJ
    'வணக்கம் தமிழ்', // Tamil
    'ബാങ്ക്‍', // Malayalam chillu (ZWJ)
    'ಕನ್ನಡ తెలుగు বাংলা ગુજરાતી ਪੰਜਾਬੀ ଓଡ଼ିଆ اردو',
    'Cost ₹ 1,25,000.50 (approx.) – 8% @ 2 kg/m² · #12; “quoted” & ‘done’!?',
    '© ® ™ ↔ ↩ ✓ ° ± × ÷ € £ $ § ¶ • … — / \\ | < > [ ] { } ~ ^ * _ + =',
    'Line one\nLine two\ttabbed',
    '',
  ])('keeps %j as it is', text => {
    expect(stripEmoji(text)).toBe(text);
    expect(hasEmoji(text)).toBe(false);
  });

  it('leaves null and undefined alone', () => {
    expect(stripEmoji(null)).toBeNull();
    expect(stripEmoji(undefined)).toBeUndefined();
    expect(hasEmoji(null)).toBe(false);
  });

  it('cleans every string of a request body, at any depth', () => {
    expect(stripEmojiDeep({ a: 'x😀', b: [1, 'y🔥', { c: 'ठीक 👍' }], d: null, e: true })).toEqual({ a: 'x', b: [1, 'y', { c: 'ठीक ' }], d: null, e: true });
  });
});

describe('ZedTextInput', () => {
  it('passes the text without emoji to onChangeText and shows it so (controlled)', () => {
    const seen: string[] = [];
    function Box() {
      const [v, setV] = useState('');
      return <ZedTextInput value={v} onChangeText={t => (seen.push(t), setV(t))} testID="box" />;
    }
    let tree!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      tree = ReactTestRenderer.create(<Box />);
    });
    const input = () => tree.root.findByType(TextInput);
    act(() => input().props.onChangeText('Unit 🔐 kg ₹'));
    expect(seen).toEqual(['Unit  kg ₹']);
    expect(input().props.value).toBe('Unit  kg ₹');
  });

  it('keeps an uncontrolled box clean as well', () => {
    let tree!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      tree = ReactTestRenderer.create(<ZedTextInput defaultValue="नमस्ते" />);
    });
    const input = () => tree.root.findByType(TextInput);
    expect(input().props.value).toBe('नमस्ते');
    act(() => input().props.onChangeText('नमस्ते 🙏'));
    expect(input().props.value).toBe('नमस्ते ');
  });
});

describe('submit-time checks refuse emoji saved on the device', () => {
  const unit: FormField = { key: 'othersUnit', label: 'Others: Unit', type: 'text' } as FormField;

  it('checkAnswer refuses a text answer with emoji, keeps Hindi and ₹', () => {
    expect(checkAnswer(unit, 'kg 🔐')).toBe(`Others: Unit: ${EMOJI_NOT_ALLOWED}`);
    expect(checkAnswer(unit, 'किलो ₹')).toBeNull();
  });

  it('validateForm refuses emoji in a text field and in a row column', () => {
    const def = {
      fields: [
        unit,
        { key: 'products', label: 'Products', type: 'rows', columns: [{ key: 'name', label: 'Name', type: 'text' }] },
      ],
    } as unknown as FormDefinition;
    const values: Record<string, unknown> = { othersUnit: '🖤', products: [{ name: 'Bolt ⚙' }] };
    const errors = validateForm(def, f => values[f.key]);
    expect(errors.get('othersUnit')).toBe(`Others: Unit: ${EMOJI_NOT_ALLOWED}`);
    expect(errors.get('products')).toBe(`Name (Products): ${EMOJI_NOT_ALLOWED}`);
  });

  it('rowErrors refuses emoji in a row column', () => {
    const cols = [{ key: 'name', label: 'Name', type: 'text' }] as FormField[];
    expect(rowErrors(cols, { name: 'Nut 🔩' }).get('name')).toBe(EMOJI_NOT_ALLOWED);
    expect(rowErrors(cols, { name: 'नट' }).size).toBe(0);
  });

  it('the HTTP client sends JSON and multipart text without emoji', async () => {
    const bodies: unknown[] = [];
    const client = new HttpClient({
      fetchImpl: async (_url, init) => {
        bodies.push(init?.body);
        return new Response('{"status":"1"}', { status: 200 });
      },
    });
    await client.postJson('https://x/api', { remarks: 'Done ✅ ठीक', n: 2 });
    expect(JSON.parse(bodies[0] as string)).toEqual({ remarks: 'Done  ठीक', n: 2 });
  });
});
