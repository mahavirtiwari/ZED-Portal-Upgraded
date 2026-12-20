import React, { useEffect, useRef, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import {
  BULLET_ITEMS,
  BULLET_MAX,
  bulletItems,
  bulletText,
  colors,
  htmlToPlain,
  NUMERIC_MAX_LENGTH,
  numericFilter,
  decimalFilter,
  plainFieldLabel,
  useAppText,
  useUi,
  VoiceInputButton,
  ZedTextInput,
} from '@zed/shared';

/**
 * 2026-12-20 (the user approved design-mockups/msme-app-basic-info-design.html): the Basic Information answers are entered the
 * ZED SA way (mobile/apps/assessor/src/screens/BasicInfoScreens.tsx) inside the ZED MSME app's own header: a white numbered
 * card per question on a light grey page, a band per section with its progress, Yes/No as two buttons, the unit and its value
 * side by side, tick chips and customers / processes as points. Each control keeps the value and rules of the control it
 * replaces (YesNo, SelectionPicker, TextField, CheckBoxGroup); the points are kept as ZED SA keeps them (@zed/shared bulletText).
 */

export const BI = {
  page: '#F4F6F7',
  band: '#E8EEF0',
  bandText: '#1A7F78',
  muted: '#5B6770',
  border: '#DDE3E6',
  chip: '#E1F2EF',
  chipText: '#135E58',
  text: '#1D2327',
  help: '#7A838A',
  placeholder: '#9AA4AB',
  counter: '#8A949B',
  star: '#C0392B',
  error: colors.error,
  surface: '#FFFFFF',
} as const;

/** The Admin's wording for a key (Admin → Texts), as plain text; the standard wording when switched off or empty. */
export function useBasicInfoText(key: string, fallback: string, fields?: Record<string, string | number>): string {
  const t = useAppText(`app.msme.basicInfo.${key}`, fields);
  const plain = t ? htmlToPlain(t.html).trim() : '';
  if (plain) return plain;
  return fields ? Object.entries(fields).reduce((s, [k, v]) => s.split(`{{${k}}}`).join(String(v)), fallback) : fallback;
}

/** Grey full-width band with the section's title and, on the right, its required questions answered ("6 of 11"). */
export function SectionBand({ title, answered, total, testID }: { title: string; answered: number; total: number; testID?: string }) {
  const progress = useBasicInfoText('answered', '{{Answered}} of {{Total}}', { Answered: answered, Total: total });
  const right = total > 0 ? progress : null;
  return (
    <View style={styles.band} testID={testID}>
      <Text style={styles.bandText}>{title}</Text>
      {right ? (
        <Text style={styles.bandRight} testID={testID ? `${testID}-progress` : undefined}>
          {right}
        </Text>
      ) : null}
    </View>
  );
}

/** The white card of one question (red border when one of its answers has an error); no coloured stripe. */
export function QuestionCard({ error, children, testID }: { error?: boolean; children: React.ReactNode; testID?: string }) {
  return (
    <View style={[styles.card, error && styles.cardError]} testID={testID}>
      {children}
    </View>
  );
}

export type Base = {
  label?: string | null;
  required?: boolean;
  error?: string | null;
  help?: string | null;
  /** The Admin's sub-heading above the question (`heading`). */
  heading?: string | null;
  /** The question's number in screen order, in the chip before the label. */
  number?: number | null;
  testID?: string;
};

/** The question after its number chip with the red required star; the help under it; the control; the field's error under it. */
export function Labelled({ label, required, error, help, heading, number, children, testID }: Base & { children: React.ReactNode }) {
  return (
    <View style={styles.field} testID={testID}>
      {heading ? <Text style={styles.heading}>{heading}</Text> : null}
      {label ? (
        <View style={styles.labelRow}>
          {number != null ? (
            <View style={styles.numberChip}>
              <Text style={styles.numberText} testID={testID ? `${testID}-number` : undefined}>
                {String(number)}
              </Text>
            </View>
          ) : null}
          <Text style={[styles.label, error != null && styles.labelError]}>
            {plainFieldLabel(label)}
            {required ? <Text style={styles.star}> *</Text> : null}
          </Text>
        </View>
      ) : null}
      {help ? <Text style={[styles.help, number != null && label ? styles.helpIndent : null]}>{help}</Text> : null}
      {children}
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

/** TextField of a number (digits only, or a decimal number), in the card's box (its error is printed by the question). */
export function NumberBox({
  value,
  onChange,
  decimal,
  maxLength,
  error,
  testID,
}: {
  value: string;
  onChange: (v: string) => void;
  decimal?: boolean;
  maxLength?: number | null;
  error?: string | null;
  testID?: string;
}) {
  const [focused, setFocused] = useState(false);
  return (
    <View testID={testID ? `${testID}-box` : undefined}>
      <View style={[styles.box, focused && styles.boxFocused, error != null && styles.boxError]}>
        <ZedTextInput
          style={styles.input}
          value={value}
          onChangeText={t => onChange(decimal ? decimalFilter(t) : numericFilter(t))}
          keyboardType={decimal ? 'decimal-pad' : 'number-pad'}
          maxLength={maxLength ?? NUMERIC_MAX_LENGTH}
          placeholderTextColor={BI.placeholder}
          onFocus={() => setFocused(true)}
          onBlur={() => setFocused(false)}
          testID={testID}
        />
      </View>
    </View>
  );
}

/** YesNo: two separate buttons with a gap, the chosen one tinted. The value stays "Yes" / "No". */
export function YesNoButtons({ value, onChange, ...base }: Base & { value: string | null; onChange: (v: string) => void }) {
  const yes = useBasicInfoText('yes', 'Yes');
  const no = useBasicInfoText('no', 'No');
  return (
    <Labelled {...base} testID={base.testID ? `${base.testID}-box` : undefined}>
      <View style={styles.segments} testID={base.testID}>
        {['Yes', 'No'].map(o => {
          const on = value === o;
          return (
            <Pressable
              key={o}
              style={[styles.segment, base.error != null && styles.boxError, on && styles.segmentOn]}
              onPress={() => onChange(o)}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              testID={base.testID ? `${base.testID}-${o}` : undefined}>
              <Text style={[styles.segmentText, on && styles.segmentTextOn]}>{o === 'Yes' ? yes : no}</Text>
            </Pressable>
          );
        })}
      </View>
    </Labelled>
  );
}

/**
 * SelectionPicker: the drop-down box opens the same "Select one" list (titled with the question, the current value chosen);
 * a locked one (the utilization's unit follows the capacity's) only says why. Its error is printed by the question.
 */
export function Select({
  items,
  value,
  onChange,
  title,
  locked = false,
  lockedNote,
  error,
  testID,
}: {
  items: string[];
  value: string;
  onChange: (v: string) => void;
  /** The question, shown under the list's title. */
  title?: string | null;
  locked?: boolean;
  lockedNote?: string;
  error?: string | null;
  testID?: string;
}) {
  const ui = useUi();
  const placeholder = useBasicInfoText('selectPlaceholder', 'Select');
  const pickTitle = useBasicInfoText('pickTitle', 'Select one');
  return (
    <View testID={testID ? `${testID}-box` : undefined}>
      <Pressable
        style={[styles.box, locked && styles.boxLocked, error != null && styles.boxError]}
        testID={testID ? `${testID}-press` : undefined}
        onPress={async () => {
          if (locked) {
            if (lockedNote) ui.toast(lockedNote);
            return;
          }
          const subtitle = plainFieldLabel(title ?? '').replace(/\*/g, '').trim();
          const i = await ui.pickOne(pickTitle, items, { subtitle: subtitle || null, selected: items.indexOf(value) });
          if (i == null) return;
          // prepareFieldValue: OK without a choice keeps the field as it was only if nothing was chosen before.
          if (i >= 0) onChange(items[i]!);
          else if (value === '') onChange('');
        }}>
        <Text style={[styles.dropText, !value && styles.placeholder]} testID={testID}>
          {value || placeholder}
        </Text>
        {locked ? null : <Text style={styles.chevron}>{'\u25BE'}</Text>}
      </Pressable>
    </View>
  );
}

/** CheckBoxGroup as tick chips: values kept in the order of the options. */
export function CheckChips({ options, value, onChange, ...base }: Base & { options: string[]; value: string[]; onChange: (v: string[]) => void }) {
  return (
    <Labelled {...base} testID={base.testID ? `${base.testID}-box` : undefined}>
      <View style={styles.chips} testID={base.testID}>
        {options.map(o => {
          const checked = value.includes(o);
          return (
            <Pressable
              key={o}
              style={[styles.check, checked && styles.checkOn]}
              onPress={() => onChange(options.filter(x => (x === o ? !checked : value.includes(x))))}
              accessibilityRole="checkbox"
              accessibilityState={{ checked }}
              testID={base.testID ? `${base.testID}-${o}` : undefined}>
              <Text style={[styles.checkText, checked && styles.checkTextOn]}>{checked ? `\u2713 ${o}` : o}</Text>
            </Pressable>
          );
        })}
      </View>
    </Labelled>
  );
}

/**
 * Customers / outsourced processes as points (ZED SA's BulletList): one box per point (100 characters, counter, voice typing),
 * ✕ removes a point when there are more, "+ Add more" up to 15 points while none is empty. Kept and sent as "• point" lines.
 */
export function BulletList({ value, onChange, ...base }: Base & { value: string; onChange: (v: string) => void }) {
  const placeholder = useBasicInfoText('bullet.placeholder', 'Type or speak (up to 100 characters)');
  const removeLabel = useBasicInfoText('bullet.remove', 'Remove point');
  const addMore = useBasicInfoText('bullet.addMore', 'Add more');
  const [items, setItems] = useState<string[]>(() => {
    const kept = bulletItems(value);
    return kept.length ? kept : [''];
  });
  const sent = useRef(value);
  // A value from outside (the draft opened again) replaces the points; our own changes do not.
  useEffect(() => {
    if (value === sent.current) return;
    sent.current = value;
    const kept = bulletItems(value);
    setItems(kept.length ? kept : ['']);
  }, [value]);
  const update = (next: string[]) => {
    setItems(next);
    const text = bulletText(next);
    sent.current = text;
    onChange(text);
  };
  const id = (suffix: string) => (base.testID ? `${base.testID}-${suffix}` : undefined);
  const canAdd = items.length < BULLET_ITEMS && items.every(i => i.trim());
  return (
    <Labelled {...base} testID={id('box')}>
      {items.map((item, index) => (
        <View key={index} style={styles.bulletRow}>
          <Text style={styles.bulletDot}>{'\u2022'}</Text>
          <View style={styles.bulletBody}>
            <View style={[styles.box, base.error != null && !item.trim() && styles.boxError]}>
              <ZedTextInput
                style={styles.input}
                value={item}
                onChangeText={v => update(items.map((x, i) => (i === index ? v.replace(/\r?\n/g, ' ') : x)))}
                maxLength={BULLET_MAX}
                autoCapitalize="words"
                placeholder={placeholder}
                placeholderTextColor={BI.placeholder}
                testID={id(`item-${index}`)}
              />
              <VoiceInputButton
                value={item}
                onChangeText={v => update(items.map((x, i) => (i === index ? v : x)))}
                maxLength={BULLET_MAX}
                size={18}
                style={styles.voice}
                testID={id(`item-${index}`)}
              />
              {items.length > 1 ? (
                <Pressable
                  onPress={() => update(items.filter((_, i) => i !== index))}
                  hitSlop={8}
                  style={styles.bulletRemove}
                  accessibilityRole="button"
                  accessibilityLabel={removeLabel}
                  testID={id(`remove-${index}`)}>
                  <Text style={styles.bulletRemoveText}>{'\u2715'}</Text>
                </Pressable>
              ) : null}
            </View>
            <Text style={styles.counter}>{`${item.length}/${BULLET_MAX}`}</Text>
          </View>
        </View>
      ))}
      <Pressable
        style={({ pressed }) => [styles.bulletAdd, !canAdd && styles.disabled, pressed && styles.pressed]}
        onPress={() => update([...items, ''])}
        disabled={!canAdd}
        accessibilityRole="button"
        accessibilityState={{ disabled: !canAdd }}
        testID={id('add')}>
        <Text style={styles.bulletAddText}>{`+ ${addMore}`}</Text>
      </Pressable>
    </Labelled>
  );
}

const styles = StyleSheet.create({
  band: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 6, backgroundColor: BI.band, minHeight: 32, paddingHorizontal: 18, paddingVertical: 6, marginBottom: 10 },
  bandText: { flexShrink: 1, fontSize: 11, fontWeight: '700', color: BI.bandText, letterSpacing: 1, textTransform: 'uppercase' },
  bandRight: { fontSize: 11, fontWeight: '700', color: BI.muted },
  card: { backgroundColor: BI.surface, borderRadius: 12, borderWidth: 1, borderColor: BI.border, paddingHorizontal: 12, paddingTop: 12, paddingBottom: 2, marginHorizontal: 14, marginBottom: 10 },
  cardError: { borderColor: BI.error },
  field: { marginBottom: 10 },
  heading: { fontSize: 16, fontWeight: '700', color: BI.text, marginBottom: 8 },
  labelRow: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 8, gap: 10 },
  numberChip: { minWidth: 26, height: 26, borderRadius: 13, backgroundColor: BI.chip, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 6 },
  numberText: { fontSize: 12, fontWeight: '800', color: BI.chipText },
  label: { flex: 1, fontSize: 14, fontWeight: '600', color: BI.text, lineHeight: 19, paddingTop: 3 },
  labelError: { color: BI.error },
  star: { color: BI.star, fontSize: 13 },
  help: { fontSize: 12, color: BI.help, marginTop: -4, marginBottom: 8 },
  helpIndent: { marginLeft: 36 },
  error: { color: BI.error, fontSize: 12, marginTop: 4 },
  box: { flexDirection: 'row', alignItems: 'center', minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: BI.border, backgroundColor: BI.surface, paddingHorizontal: 10 },
  boxFocused: { borderColor: BI.bandText },
  boxError: { borderColor: BI.error },
  boxLocked: { backgroundColor: BI.page },
  input: { flex: 1, fontSize: 14, color: BI.text, paddingVertical: 10 },
  dropText: { flex: 1, fontSize: 14, color: BI.text, paddingVertical: 10 },
  placeholder: { color: BI.placeholder },
  chevron: { fontSize: 14, color: BI.muted, marginLeft: 6 },
  segments: { flexDirection: 'row', gap: 12 },
  segment: { flex: 1, minHeight: 44, borderRadius: 10, alignItems: 'center', justifyContent: 'center', borderWidth: 1.5, borderColor: BI.border, backgroundColor: BI.surface },
  segmentOn: { backgroundColor: BI.chip, borderColor: BI.bandText },
  segmentText: { fontSize: 14, fontWeight: '600', color: BI.muted },
  segmentTextOn: { color: BI.chipText, fontWeight: '800' },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginBottom: 4 },
  check: { minHeight: 34, borderRadius: 17, borderWidth: 1, borderColor: BI.border, backgroundColor: BI.surface, paddingHorizontal: 12, justifyContent: 'center' },
  checkOn: { borderColor: BI.bandText, backgroundColor: BI.chip },
  checkText: { fontSize: 13, fontWeight: '600', color: '#3C474E' },
  checkTextOn: { color: BI.chipText, fontWeight: '700' },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 6, gap: 4 },
  bulletDot: { width: 14, fontSize: 18, lineHeight: 44, color: BI.chipText, fontWeight: '700' },
  bulletBody: { flex: 1 },
  voice: { alignSelf: 'center', padding: 2 },
  bulletRemove: { marginLeft: 4, padding: 4 },
  bulletRemoveText: { fontSize: 15, fontWeight: '700', color: BI.star },
  counter: { fontSize: 11, color: BI.counter, textAlign: 'right', marginTop: 3 },
  bulletAdd: { alignItems: 'center', justifyContent: 'center', minHeight: 40, borderRadius: 10, borderWidth: 1, borderColor: BI.chipText, backgroundColor: BI.surface, marginTop: 2, marginLeft: 18 },
  bulletAddText: { fontSize: 13, fontWeight: '700', color: BI.chipText },
  disabled: { opacity: 0.5 },
  pressed: { opacity: 0.85 },
});
