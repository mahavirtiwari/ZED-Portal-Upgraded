import React, { forwardRef, useCallback, useState } from 'react';
import { TextInput, type TextInputProps } from 'react-native';
import { stripEmoji } from '../../forms/noEmoji';

/**
 * 2026-12-01: the text box of every app screen, in place of React Native's TextInput (lint stops a raw one). Emoji typed
 * or pasted are dropped as they arrive ({@link stripEmoji}); the rest of the props pass through unchanged.
 * A controlled box gets the cleaned text in onChangeText and React Native puts it back on screen; an uncontrolled one
 * (no `value`) is kept here so the emoji leave the screen too.
 */
const NoEmojiTextInput = forwardRef<React.ComponentRef<typeof TextInput>, TextInputProps>(function ZedTextInput({ value, defaultValue, onChangeText, ...rest }, ref) {
  const [own, setOwn] = useState(defaultValue ?? '');
  const controlled = value !== undefined;
  const handleChangeText = useCallback(
    (t: string) => {
      const clean = stripEmoji(t);
      if (!controlled) setOwn(clean);
      onChangeText?.(clean);
    },
    [controlled, onChangeText],
  );
  return <TextInput ref={ref} {...rest} value={controlled ? value : own} onChangeText={handleChangeText} />;
});

/** `ZedTextInput.State` is React Native's TextInput.State (the focused box), so no screen needs the raw TextInput. */
export const ZedTextInput = Object.assign(NoEmojiTextInput, { State: TextInput.State });
