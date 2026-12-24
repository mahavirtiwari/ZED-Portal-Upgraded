import React, { useState } from 'react';
import { TextInput, type TextInputProps } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { plainId } from '../src/forms/plainIds';
import { OutlinedInput } from '../src/ui/components/Form';
import { ZedTextInput, type ZedTextInputProps } from '../src/ui/components/ZedTextInput';

describe('plainId (2026-12-24: no superscript digit in a ZED ID)', () => {
  // The same cases as the server's (backend PlainIdsTests).
  it.each([
    ['superscript', 'ZEDM00\u00b9\u00b2\u00b3\u2074\u2075\u2070', 'ZEDM00123450'],
    ['subscript', 'ZEDM0\u2081\u2082\u2089', 'ZEDM0129'],
    ['full-width', '\uff3a\uff25\uff24\uff2d\uff10\uff11\uff0d\uff3f', 'ZEDM01-_'],
    ['circled', 'ZEDM\u2460\u2461\u24ea', 'ZEDM120'],
    ['Devanagari', 'ZEDM\u0967\u0968\u0969', 'ZEDM123'],
    ['Bengali, Tamil, Gujarati', '\u09e7\u0be8\u0ae9', '123'],
    ['Arabic-Indic, Urdu', '\u0661\u06f2', '12'],
    ['mathematical bold', 'ZEDM\u{1d7cf}\u{1d7d0}', 'ZEDM12'],
    ['long dashes', 'UDYAM\u2013UP\u201400\u22121', 'UDYAM-UP-00-1'],
    ['characters that cannot be seen', '\ufeffZED\u200bM\u200d00\u200e1\u00ad\ufe0f', 'ZEDM001'],
    ['superscript and accented letters', 'Z\u1d31D\u1d39 \u00e9', 'ZEDM e'],
    ['no-break space', 'A\u00a0B', 'A B'],
    ['emoji and Hindi letters', 'ZEDM1\u{1f600}\u0915', 'ZEDM1'],
  ])('%s', (_name, typed, plain) => expect(plainId(typed)).toBe(plain));

  it.each(['', 'zedm000123', ' ZEDM000123 ', 'name.1@example.com', '12.50', 'UDYAM-UP-00-0000001'])('keeps %j', text => expect(plainId(text)).toBe(text));

  it('leaves null and undefined alone', () => {
    expect(plainId(null)).toBeNull();
    expect(plainId(undefined)).toBeUndefined();
  });
});

describe('ZedTextInput with IDs and numbers', () => {
  const typed = 'ZEDM00\u2075 \u0915';
  function type(props: ZedTextInputProps): { text: string; box: TextInputProps } {
    let text = '';
    function Box() {
      const [v, setV] = useState('');
      return <ZedTextInput {...props} value={v} onChangeText={t => ((text = t), setV(t))} />;
    }
    let tree!: ReactTestRenderer.ReactTestRenderer;
    act(() => void (tree = ReactTestRenderer.create(<Box />)));
    act(() => tree.root.findByType(TextInput).props.onChangeText(typed));
    const box = tree.root.findByType(TextInput).props as TextInputProps;
    expect(box.value).toBe(text);
    act(() => tree.unmount());
    return { text, box };
  }

  it('changes look-alikes as they are typed in an ID box, on the keyboard without suggestions', () => {
    const { text, box } = type({ idText: true, autoCapitalize: 'characters' });
    expect(text).toBe('ZEDM005 ');
    expect(box).toMatchObject({ keyboardType: 'visible-password', autoCorrect: false, autoCapitalize: 'characters' });
    expect(box).not.toHaveProperty('idText');
  });

  it.each(['number-pad', 'numeric', 'decimal-pad', 'phone-pad', 'email-address'] as const)('changes them in every %s box', keyboardType => {
    const { text, box } = type({ keyboardType });
    expect(text).toBe('ZEDM005 ');
    expect(box.keyboardType).toBe(keyboardType);
  });

  it('keeps free text, comments and passwords as typed', () => {
    expect(type({}).text).toBe(typed);
    expect(type({ multiline: true }).text).toBe(typed);
    expect(type({ secureTextEntry: true, idText: true }).text).toBe(typed);
  });

  it('goes through OutlinedInput', () => {
    const seen = jest.fn();
    let tree!: ReactTestRenderer.ReactTestRenderer;
    act(() => void (tree = ReactTestRenderer.create(<OutlinedInput value="" onChangeText={seen} idText testID="id" />)));
    act(() => tree.root.findByType(TextInput).props.onChangeText('\uff3aED\u00b2'));
    expect(seen).toHaveBeenCalledWith('ZED2');
    act(() => tree.unmount());
  });
});
