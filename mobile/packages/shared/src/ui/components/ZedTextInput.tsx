import React, { forwardRef, useCallback, useState } from 'react';
import { TextInput, type KeyboardTypeOptions, type TextInputProps } from 'react-native';
import { stripEmoji } from '../../forms/noEmoji';
import { plainId } from '../../forms/plainIds';

export type ZedTextInputProps = TextInputProps & {
  /**
   * 2026-12-24: the box takes an ID or code (ZED ID, assessor ID, PAN, GSTIN, IFSC …): plain letters and digits only, whatever the
   * keyboard ({@link plainId}), on the keyboard with English letters and digits and without word suggestions.
   */
  idText?: boolean;
};

/** Keyboards of number and e-mail boxes: their text is cleaned as an ID's, without asking for it. */
const PLAIN_KEYBOARDS: ReadonlySet<KeyboardTypeOptions> = new Set<KeyboardTypeOptions>([
  'number-pad', 'numeric', 'decimal-pad', 'phone-pad', 'email-address', 'visible-password',
]);

/**
 * 2026-12-01: the text box of every app screen, in place of React Native's TextInput (lint stops a raw one). Emoji typed
 * or pasted are dropped as they arrive ({@link stripEmoji}); the rest of the props pass through unchanged.
 * A controlled box gets the cleaned text in onChangeText and React Native puts it back on screen; an uncontrolled one
 * (no `value`) is kept here so the emoji leave the screen too.
 * 2026-12-24: ID, number and e-mail boxes also get their look-alike digits and letters changed to plain ones ({@link plainId}).
 */
const NoEmojiTextInput = forwardRef<React.ComponentRef<typeof TextInput>, ZedTextInputProps>(function ZedTextInput({ value, defaultValue, onChangeText, idText, ...rest }, ref) {
  const [own, setOwn] = useState(defaultValue ?? '');
  const controlled = value !== undefined;
  const { keyboardType, secureTextEntry, multiline } = rest;
  const plain = !secureTextEntry && !multiline && (idText || (keyboardType != null && PLAIN_KEYBOARDS.has(keyboardType)));
  const handleChangeText = useCallback(
    (t: string) => {
      const clean = plain ? plainId(t) : stripEmoji(t);
      if (!controlled) setOwn(clean);
      onChangeText?.(clean);
    },
    [controlled, onChangeText, plain],
  );
  const idProps: TextInputProps = idText ? { keyboardType: keyboardType && keyboardType !== 'default' ? keyboardType : 'visible-password', autoCorrect: false } : {};
  return <TextInput ref={ref} {...rest} {...idProps} value={controlled ? value : own} onChangeText={handleChangeText} />;
});

/** `ZedTextInput.State` is React Native's TextInput.State (the focused box), so no screen needs the raw TextInput. */
export const ZedTextInput = Object.assign(NoEmojiTextInput, { State: TextInput.State });
