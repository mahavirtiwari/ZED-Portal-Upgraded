import React, { useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import Svg, { Path } from 'react-native-svg';
import {
  basicInfoValue,
  COMMENT_LENGTH,
  formatDate,
  decimalFilter,
  isBasicInfoFieldShown,
  isFormChangedRefusal,
  isNetworkAvailable,
  isSuccess,
  NUMERIC_MAX_LENGTH,
  numericFilter,
  percentageFilter,
  PhotosField,
  RowsFormField,
  REQUIRED,
  rowErrors,
  stampFormAnswers,
  useNavigation,
  useRoute,
  useUi,
  validateBasicInformation,
  VoiceInputButton,
  valueOrNull,
  zedDevice,
  ZedTextInput,
  type Capturer,
  type FormDefinition,
  type FormField,
  type PhotoData,
  type PhotoStore,
} from '@zed/shared';
import countries from '../assets/countries.json';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { useT } from '../content/texts';
import { basicInfoSubmitted, submitBasicInformation } from '../flows/submissions';
import { ASSESSOR_BASIC_INFO, BUILT_IN_BASIC_INFO, CAPACITY_UNITS, ENERGY_SOURCES, STANDARD_KEYS } from '../forms';
import { useSaPhotoCapture } from '../photo/capture';
import { DATA_ERROR, newBasicInformation, normalizeBasicInformation, Status, YES, type BasicInformation, type ProductDetails, type RawMaterialDetails } from '../models';
import { C, HeroHeader, Page, z, ZButton, ZIcon, ZScroll, useBottomInset } from '../ui/zed';
import { randomUuid } from '../util/uuid';

const countryNames = () => (countries as Array<{ name?: string }>).map(c => c.name ?? '').filter(Boolean);

function useForm(app: SaApp): FormDefinition {
  useSyncExternalStore(
    l => app.forms.subscribe(l),
    () => app.forms.getRevision(),
  );
  return app.forms.get(ASSESSOR_BASIC_INFO);
}

/**
 * 2026-12-02 (approved): a unit drop-down immediately followed by its value is shown as one card. Paired by the form's keys
 * ("…Units" then "…Value", as the standard capacity and utilization questions) or by labels "<same question> (unit)" /
 * "<same question> (value)" in the same section; anything else stays two questions. Both answers stay separate fields.
 */
const UNIT_SUFFIX = /\(\s*unit\s*\)\s*$/i;
const VALUE_SUFFIX = /\(\s*value\s*\)\s*$/i;
export function isUnitValuePair(unit: FormField, value: FormField): boolean {
  if (unit.type !== 'dropdown' || (value.type !== 'number' && value.type !== 'decimal')) return false;
  const byKey = /Units?$/.test(unit.key) && /Value$/.test(value.key) && unit.key.replace(/Units?$/, '') === value.key.replace(/Value$/, '');
  const base = (label: string | null | undefined, suffix: RegExp) => plainLabel((label ?? '').replace(suffix, '')).trim().toLowerCase();
  const byLabel =
    UNIT_SUFFIX.test(unit.label ?? '') && VALUE_SUFFIX.test(value.label ?? '') && unit.section === value.section && base(unit.label, UNIT_SUFFIX) === base(value.label, VALUE_SUFFIX);
  return byKey || byLabel;
}

/** The pair's question: the value's label without "(value)", else the unit's without "(unit)" (the built-in form's "Enter Value"). */
export function pairTitle(unit: FormField, value: FormField): string {
  if (VALUE_SUFFIX.test(value.label ?? '')) return plainLabel((value.label ?? '').replace(VALUE_SUFFIX, '').trim());
  return plainLabel((unit.label ?? '').replace(UNIT_SUFFIX, '').trim());
}

/** The design's trash icon (delete, in red). */
function TrashIcon({ size = 18, color = C.danger }: { size?: number; color?: string }) {
  const sp = { fill: 'none', stroke: color, strokeWidth: 1.8, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const };
  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      <Path d="M3 6h18" {...sp} />
      <Path d="M8 6V4a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v2" {...sp} />
      <Path d="M5 6l1 14a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-14" {...sp} />
      <Path d="M10 11v6M14 11v6" {...sp} />
    </Svg>
  );
}

const builtInColumns = (key: string) => BUILT_IN_BASIC_INFO.fields.find(f => f.key === key)!.columns!;

// ------------------------------------------------------------------ the design's form controls
// Each one keeps the behaviour of the @zed/shared control it stands in for (TextField, YesNo, SelectionPicker,
// MultiSelectionPicker, CheckBoxGroup, MultiRow, CustomFormField): the same filters, limits, dialogs and testIDs.

/** Grey full-width band with the section's title in ZED orange. */
function SectionBand({ title, right }: { title: string; right?: string }) {
  return (
    <View style={styles.band}>
      <Text style={styles.bandText}>{title.toUpperCase()}</Text>
      {right ? <Text style={styles.bandRight}>{right}</Text> : null}
    </View>
  );
}

type Base = {
  label?: string | null;
  required?: boolean;
  error?: string | null;
  help?: string | null;
  heading?: string | null;
  /** 2026-12-02: the question's number (visible questions only), shown in a light orange chip. */
  number?: number | null;
  testID?: string;
};

/** "7. What is…" of the built-in form: the number is drawn in its chip, so the label's own is dropped. */
const plainLabel = (label: string | null | undefined) => (label ?? '').replace(/^\s*\d+\.\s*/, '');

/**
 * 2026-12-02 (redesign): the question as the Admin wrote it (sentence case, no capitals) after its number chip, with the red
 * required star; the help under it; the control; the field's error under the control.
 */
function Labelled({ label, required, error, help, heading, number, children, testID }: Base & { children: React.ReactNode }) {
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
            {plainLabel(label)}
            {required ? <Text style={styles.star}> *</Text> : null}
          </Text>
        </View>
      ) : null}
      {help ? <Text style={styles.help}>{help}</Text> : null}
      {children}
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

/** TextField: digits only (numeric), a number (decimal) or 0..100 (percentage); multi-line with a counter. */
function TextBox({
  value,
  onChange,
  numeric,
  decimal,
  percentage,
  maxLength,
  multiline,
  autoCapitalize,
  ...base
}: Base & {
  value: string;
  onChange: (v: string) => void;
  numeric?: boolean;
  decimal?: boolean;
  percentage?: boolean;
  maxLength?: number | null;
  multiline?: boolean;
  autoCapitalize?: 'none' | 'sentences' | 'words' | 'characters';
}) {
  const [focused, setFocused] = useState(false);
  const limit = maxLength ?? (multiline ? COMMENT_LENGTH : numeric ? NUMERIC_MAX_LENGTH : undefined);
  return (
    <Labelled {...base} testID={base.testID ? `${base.testID}-box` : undefined}>
      <View style={[styles.box, focused && styles.boxFocused, base.error != null && styles.boxError]}>
        <ZedTextInput
          style={[styles.input, multiline && styles.inputMulti]}
          value={value}
          onChangeText={t => onChange(percentage ? percentageFilter(value, t) : numeric ? numericFilter(t) : decimal ? decimalFilter(t) : t)}
          multiline={multiline}
          keyboardType={numeric ? 'number-pad' : decimal ? 'decimal-pad' : 'default'}
          maxLength={limit}
          autoCapitalize={autoCapitalize ?? (multiline ? 'sentences' : 'words')}
          placeholderTextColor={C.tMuted}
          onFocus={() => setFocused(true)}
          onBlur={() => setFocused(false)}
          testID={base.testID}
        />
        {/* 2026-11-21: voice typing in the comment boxes; 2026-12-04 (the product owner): in every text box that is not a number. */}
        {!numeric && !decimal && !percentage ? (
          <VoiceInputButton value={value} onChangeText={onChange} maxLength={limit} style={multiline ? styles.voice : styles.voiceLine} testID={base.testID} />
        ) : null}
      </View>
      {multiline && limit ? <Text style={styles.counter}>{`${value.length}/${limit}`}</Text> : null}
    </Labelled>
  );
}

/** YesNo (2026-12-02): two buttons side by side (2026-12-03: apart, with a gap), the chosen one tinted with an orange border and dark orange text. */
function RadioPair({ value, onChange, ...base }: Base & { value: string | null; onChange: (v: string) => void }) {
  const t = useT();
  return (
    <Labelled {...base}>
      <View style={[styles.segments, base.error != null && styles.boxError]} testID={base.testID ? `${base.testID}-switch` : undefined}>
        {['Yes', 'No'].map(o => {
          const on = value === o;
          return (
            <Pressable
              key={o}
              style={[styles.segment, on && styles.segmentOn]}
              onPress={() => onChange(o)}
              accessibilityRole="radio"
              accessibilityState={{ selected: on }}
              testID={base.testID ? `${base.testID}-${o}` : undefined}
            >
              <Text style={[styles.segmentText, on && styles.segmentTextOn]}>{o === 'Yes' ? t('common.yes') : t('common.no')}</Text>
            </Pressable>
          );
        })}
      </View>
    </Labelled>
  );
}

/** The drop-down look: value (or the placeholder) with a chevron, or a calendar mark for dates; opens the dialog. */
function DropBox({ text, placeholder, onPress, error, calendar, locked, testID }: { text: string; placeholder: string; onPress: () => void; error?: string | null; calendar?: boolean; locked?: boolean; testID?: string }) {
  return (
    <Pressable style={[styles.box, locked && styles.boxLocked, error != null && styles.boxError]} onPress={onPress} testID={testID ? `${testID}-press` : undefined}>
      {calendar ? (
        <View style={styles.calendar}>
          <ZIcon name="calendar" size={18} color={C.primary} />
        </View>
      ) : null}
      <Text style={[styles.dropText, !text && styles.placeholder]} testID={testID}>
        {text || placeholder}
      </Text>
      {calendar ? null : <ZIcon name={locked ? 'lock' : 'chevron-down'} size={locked ? 16 : 18} color={C.tMuted} />}
    </Pressable>
  );
}

/** SelectionPicker: "Pick" dialog with the items and OK/Cancel. */
function Select({ items, value, onChange, locked, ...base }: Base & { items: string[]; value: string; onChange: (v: string) => void; locked?: string }) {
  const ui = useUi();
  const t = useT();
  return (
    <Labelled {...base} testID={base.testID ? `${base.testID}-box` : undefined}>
      <DropBox
        text={value}
        placeholder={t('basicInfo.selectPlaceholder')}
        error={base.error}
        locked={locked != null}
        testID={base.testID}
        onPress={async () => {
          // 2026-12-03: a unit that follows another answer (the utilization's) cannot be chosen; tapping says why.
          if (locked != null) return ui.toast(locked);
          const i = await ui.pickOne(t('basicInfo.pickTitle'), items);
          if (i == null) return;
          // prepareFieldValue: OK without a choice keeps the field as it was only if nothing was chosen before.
          if (i >= 0) onChange(items[i]!);
          else if (value === '') onChange('');
        }}
      />
    </Labelled>
  );
}

/** MultiSelectionPicker: the chosen values as chips (joined with ", " in the order they were ticked). */
function MultiSelect({ items, value, onChange, ...base }: Base & { items: string[]; value: string; onChange: (v: string) => void }) {
  const ui = useUi();
  const t = useT();
  const [selected, setSelected] = useState<number[]>(() => {
    const values = value ? value.split(', ') : [];
    return items.map((it, i) => (values.includes(it) ? i : -1)).filter(i => i >= 0);
  });
  const chosen = value ? value.split(', ') : [];
  return (
    <Labelled {...base}>
      {chosen.length ? (
        <View style={styles.chips}>
          {chosen.map(c => (
            <View key={c} style={styles.chip}>
              <Text style={styles.chipText}>{c}</Text>
            </View>
          ))}
        </View>
      ) : (
        <Text style={styles.none}>{t('basicInfo.noneSelected')}</Text>
      )}
      <DropBox
        text=""
        placeholder={chosen.length ? t('basicInfo.addMore') : t('basicInfo.add')}
        error={base.error}
        testID={base.testID}
        onPress={async () => {
          // 2026-12-03: the sheet is titled with the question and worded from Admin → Texts.
          const res = await ui.pickMany(base.label ? plainLabel(base.label) : t('basicInfo.pickTitle'), items, selected, {
            search: t('basicInfo.pickMany.search'),
            noMatch: t('basicInfo.pickMany.noMatch'),
            selected: t('basicInfo.pickMany.selected', { Count: '{{Count}}' }),
            clear: t('basicInfo.pickMany.clear'),
            done: t('basicInfo.pickMany.done'),
          });
          if (res == null) return;
          setSelected(res);
          onChange(
            res
              .filter(i => i < items.length)
              .map(i => items[i]!)
              .join(', '),
          );
        }}
      />
    </Labelled>
  );
}

/** CheckBoxGroup: values kept in the order of the options. */
function CheckGroup({ options, value, onChange, ...base }: Base & { options: string[]; value: string[]; onChange: (v: string[]) => void }) {
  return (
    <Labelled {...base}>
      <View style={styles.chips}>
        {options.map(o => {
          const checked = value.includes(o);
          return (
            <Pressable
              key={o}
              style={[styles.check, checked && styles.checkOn]}
              onPress={() => onChange(options.filter(x => (x === o ? !checked : value.includes(x))))}
              accessibilityRole="checkbox"
              accessibilityState={{ checked }}
              testID={base.testID ? `${base.testID}-${o}` : undefined}
            >
              {checked ? <ZIcon name="check" size={14} color={C.primaryText} strokeWidth={2.6} /> : null}
              <Text style={[styles.checkText, checked && styles.checkTextOn]}>{o}</Text>
            </Pressable>
          );
        })}
      </View>
    </Labelled>
  );
}

/** 2026-12-04 (the product owner): customers / processes as points, 100 characters each, "Add more" for the next one. */
export const BULLET_MAX = 100;
export const BULLET_ITEMS = 15;
const BULLET = '\u2022 ';
/** The points of a stored answer: one per line, the bullet taken off (an older answer without bullets is one point). */
export const bulletItems = (text: string): string[] =>
  text
    .split(/\r?\n/)
    .map(l => l.replace(/^\s*[\u2022*-]\s*/, '').trim())
    .filter(Boolean)
    .flatMap(fitPoint);

/**
 * 2026-12-04 (ZED SA audit): an answer saved before the points (one long line) is split into points of at most BULLET_MAX
 * characters, at commas or semicolons first, else between words, so every point can still be edited.
 */
function fitPoint(line: string): string[] {
  if (line.length <= BULLET_MAX) return [line];
  const pack = (pieces: string[], joiner: string) => {
    const out: string[] = [];
    for (const piece of pieces) {
      const last = out[out.length - 1];
      if (last != null && last.length + joiner.length + piece.length <= BULLET_MAX) out[out.length - 1] = last + joiner + piece;
      else out.push(piece);
    }
    return out;
  };
  const chop = (word: string) => (word.length <= BULLET_MAX ? [word] : word.match(new RegExp(`.{1,${BULLET_MAX}}`, 'g')) ?? []);
  const words = (piece: string) => (piece.length <= BULLET_MAX ? [piece] : pack(piece.split(/\s+/).flatMap(chop), ' '));
  return pack(line.split(/\s*[,;]\s*/).filter(Boolean).flatMap(words), ', ');
}

/** The answer kept and sent: "• point" lines; empty points left out. */
export const bulletText = (items: string[]): string =>
  items
    .map(i => i.trim())
    .filter(Boolean)
    .map(i => BULLET + i)
    .join('\n');

function BulletList({ value, onChange, ...base }: Base & { value: string; onChange: (v: string) => void }) {
  const t = useT();
  const [items, setItems] = useState<string[]>(() => {
    const kept = bulletItems(value);
    return kept.length ? kept : [''];
  });
  const sent = useRef(value);
  // A value from outside (a draft opened again, the server's answer) replaces the points; our own changes do not.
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
          <View style={{ flex: 1 }}>
            <View style={[styles.box, base.error != null && !item.trim() && styles.boxError]}>
              <ZedTextInput
                style={styles.input}
                value={item}
                onChangeText={v => update(items.map((x, i) => (i === index ? v.replace(/\r?\n/g, ' ') : x)))}
                maxLength={BULLET_MAX}
                autoCapitalize="words"
                placeholder={t('basicInfo.bullet.placeholder')}
                placeholderTextColor={C.tMuted}
                testID={id(`item-${index}`)}
              />
              <VoiceInputButton
                value={item}
                onChangeText={v => update(items.map((x, i) => (i === index ? v : x)))}
                maxLength={BULLET_MAX}
                style={styles.voiceLine}
                testID={id(`item-${index}`)}
              />
              {items.length > 1 ? (
                <Pressable
                  onPress={() => update(items.filter((_, i) => i !== index))}
                  hitSlop={8}
                  style={styles.bulletRemove}
                  accessibilityRole="button"
                  accessibilityLabel={t('basicInfo.bullet.remove')}
                  testID={id(`remove-${index}`)}
                >
                  <ZIcon name="close" size={16} color={C.danger} />
                </Pressable>
              ) : null}
            </View>
            <Text style={styles.counter}>{`${item.length}/${BULLET_MAX}`}</Text>
          </View>
        </View>
      ))}
      <Pressable
        style={({ pressed }) => [styles.bulletAdd, !canAdd && { opacity: 0.5 }, pressed && { opacity: 0.85 }]}
        onPress={() => update([...items, ''])}
        disabled={!canAdd}
        accessibilityRole="button"
        accessibilityState={{ disabled: !canAdd }}
        testID={id('add')}
      >
        <ZIcon name="plus" size={16} color={C.primaryDark} strokeWidth={2.4} />
        <Text style={styles.bulletAddText}>{t('basicInfo.bullet.addMore')}</Text>
      </Pressable>
    </Labelled>
  );
}

/** MultiRow: the rows (edit / delete) and the outlined "+ Add" pill. */
function RowList<T extends { id: string }>({
  rows,
  rowText,
  addLabel,
  onAdd,
  onEdit,
  onDelete,
  ...base
}: Base & { rows: T[]; rowText: (row: T) => string; addLabel: string; onAdd: () => void; onEdit: (row: T) => void; onDelete: (row: T) => void }) {
  const ui = useUi();
  const t = useT();
  return (
    <Labelled {...base}>
      {rows.map((row, index) => (
        <View key={row.id} style={styles.rowItem}>
          <View style={styles.rowIndex}>
            <Text style={styles.rowIndexText}>{index + 1}</Text>
          </View>
          <Text style={styles.rowText}>
            {rowText(row)}
          </Text>
          <Pressable onPress={() => onEdit(row)} hitSlop={8} style={styles.rowAction} accessibilityLabel="Edit" testID={base.testID ? `${base.testID}-edit-${index}` : undefined}>
            <ZIcon name="edit" size={18} color={C.primaryDark} />
          </Pressable>
          <Pressable
            style={styles.rowAction}
            hitSlop={8}
            accessibilityLabel="Delete"
            testID={base.testID ? `${base.testID}-delete-${index}` : undefined}
            onPress={() =>
              // Positive "No" and negative "Yes", as the legacy dialog.
              ui.alert(t('basicInfo.deleteRow.title'), t('basicInfo.deleteRow.message'), [{ text: t('common.yes'), onPress: () => onDelete(row) }, { text: t('common.no') }])
            }
          >
            <TrashIcon />
          </Pressable>
        </View>
      ))}
      <Pressable style={({ pressed }) => [styles.addButton, pressed && { opacity: 0.85 }]} onPress={onAdd} accessibilityRole="button" testID={base.testID ? `${base.testID}-add` : undefined}>
        <ZIcon name="plus" size={16} color={C.tInverse} strokeWidth={2.4} />
        <Text style={styles.addButtonText}>{addLabel}</Text>
      </Pressable>
    </Labelled>
  );
}

const asText = (v: unknown) => (v == null ? '' : Array.isArray(v) ? v.join(', ') : String(v));
const asList = (v: unknown): string[] => (Array.isArray(v) ? v.map(String) : typeof v === 'string' && v ? v.split(', ') : []);

/**
 * CustomFormField: a field the Admin added (text, whole number, decimal number, date, yes/no, drop-down, multi-select
 * list, check boxes, photo). Values: text as typed, Yes/No, the chosen option(s) (a list for multi-select and check
 * boxes), dates as `yyyy-MM-dd`, photos as the captured photos (sent as their ids, files with SubmitBasicInfoPhotos).
 */
export function FormFieldControl({
  field,
  value,
  onChange,
  error,
  sourceOptions,
  label,
  number,
  capturer,
  store,
}: {
  field: FormField;
  value: unknown;
  onChange: (v: unknown) => void;
  error?: string | null;
  sourceOptions?: (source: string) => string[];
  label?: string;
  number?: number | null;
  /** 2026-12-09: for an Admin's own photo field (as the photo columns of repeating entries); without them it is not shown. */
  capturer?: Capturer;
  store?: PhotoStore;
}) {
  const t = useT();
  const options = field.options?.length ? field.options : field.optionsSource && sourceOptions ? sourceOptions(field.optionsSource) : [];
  const base: Base = { label: label ?? field.label, required: field.required, error, help: field.help, heading: field.heading, number, testID: `field-${field.key}` };
  switch (field.type) {
    case 'photo':
      // 2026-12-09: an Admin's own photo field (1-5 photos).
      if (!capturer || !store) return null;
      return (
        <Labelled {...base}>
          <PhotosField
            photos={Array.isArray(value) ? (value as unknown[]).filter((p): p is PhotoData => !!p && typeof p === 'object') : []}
            maxPhotos={field.maxItems ?? 1}
            onChange={onChange}
            capturer={capturer}
            store={store}
            testID={`${base.testID}-photos`}
          />
        </Labelled>
      );
    case 'number':
    case 'decimal':
      return <TextBox {...base} value={asText(value)} onChange={onChange} numeric={field.type === 'number'} decimal={field.type === 'decimal'} maxLength={field.maxLength} />;
    case 'yesno':
      return <RadioPair {...base} value={typeof value === 'string' ? value : null} onChange={onChange} />;
    case 'dropdown':
      return <Select {...base} items={options} value={asText(value)} onChange={onChange} />;
    case 'multiselect':
      return <MultiSelect {...base} items={options} value={asList(value).join(', ')} onChange={v => onChange(v ? v.split(', ') : [])} />;
    case 'checkboxes':
      return <CheckGroup {...base} options={options} value={asList(value)} onChange={onChange} />;
    case 'date':
      return (
        <Labelled {...base} testID={`${base.testID}-box`}>
          <DropBox
            text={asText(value)}
            placeholder={t('basicInfo.selectDate')}
            calendar
            error={error}
            testID={base.testID}
            onPress={async () => {
              const picked = await zedDevice().pickDate(typeof value === 'string' && value ? value : null);
              if (picked != null) onChange(picked);
            }}
          />
        </Labelled>
      );
    default:
      return <TextBox {...base} value={asText(value)} onChange={onChange} maxLength={field.maxLength ?? 4000} autoCapitalize="sentences" />;
  }
}

/**
 * BasicInformationActivity. New in V4: built from the Admin's form (docs/mobile/APP-FORMS.md `assessor.basicInfo`):
 * labels, help, order, required, disabled fields and the Admin's own fields; standard fields keep their legacy
 * behaviour. A server definition is numbered by position (1, 2, …), as the legacy labels were.
 */
export function BasicInformationScreen() {
  const app = useSa();
  // 2026-11-16: the photo columns of the Admin's repeating entries.
  const rowsCapturer = useSaPhotoCapture();
  const ui = useUi();
  const nav = useNavigation();
  const bottomInset = useBottomInset();
  const t = useT();
  const def = useForm(app);
  const d = app.details!;
  const info = useMemo(() => {
    if (d.saBasicInformation == null) d.saBasicInformation = newBasicInformation();
    const b = normalizeBasicInformation(d.saBasicInformation);
    // 2026-12-03 (the user): the utilization is in the capacity's unit, also for an answer saved before the rule.
    if (b.monthlyManufacturingCapacityUnits && b.monthlyUtilizationUnits !== b.monthlyManufacturingCapacityUnits)
      b.monthlyUtilizationUnits = b.monthlyManufacturingCapacityUnits;
    return b;
  }, [d]);
  const [errors, setErrors] = useState<Map<string, string>>(new Map());
  const [, rerender] = useState(0);
  const saveTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  /** 2026-12-02: "Draft saved 9:41 AM" once the auto-save or Save ran. */
  const [savedAt, setSavedAt] = useState<string | null>(null);
  const saved = () => setSavedAt(formatDate(new Date(), 'h:mm a'));

  useEffect(() => {
    isNetworkAvailable()
      .then(online => (online ? app.forms.refresh(ASSESSOR_BASIC_INFO, () => app.api.getFormDefinition(ASSESSOR_BASIC_INFO)) : false))
      .catch(() => undefined);
    return () => {
      if (saveTimer.current) clearTimeout(saveTimer.current);
    };
  }, [app]);

  const change = (apply: (b: BasicInformation) => void, key?: string, immediate = false) => {
    apply(info);
    if (key && errors.has(key)) {
      const e = new Map(errors);
      e.delete(key);
      setErrors(e);
    }
    rerender(x => x + 1);
    if (saveTimer.current) clearTimeout(saveTimer.current);
    if (immediate) app.update().then(saved, () => undefined);
    else saveTimer.current = setTimeout(() => app.update().then(saved, () => undefined), 500);
  };
  const setValue = (key: string, v: unknown) => change(b => ((b as unknown as Record<string, unknown>)[key] = v), key);
  /** 2026-12-03 (the user: "what is selected in first, fix the same for 2nd"): the capacity's unit is the utilization's too. */
  const setUnit = (key: string, v: string) => {
    if (key === 'monthlyManufacturingCapacityUnits') info.monthlyUtilizationUnits = v;
    setValue(key, v);
  };
  const str = (key: string) => {
    const v = basicInfoValue(info, { key, custom: false });
    return typeof v === 'string' ? v : '';
  };

  const onProceed = async (save: boolean) => {
    if (info.monthlyManufacturingCapacityUnits) info.monthlyUtilizationUnits = info.monthlyManufacturingCapacityUnits;
    const e = validateBasicInformation(def, info, { utilizationAboveCapacity: t('basicInfo.utilizationAboveCapacity') });
    setErrors(e);
    if (e.size > 0) {
      const reason = [...e.values()].find(m => m !== REQUIRED);
      ui.toast(reason ?? DATA_ERROR);
      return;
    }
    if (info.rawMaterialImported !== YES) info.rawMaterialsList = [];
    stampFormAnswers(def, info, STANDARD_KEYS);
    if (saveTimer.current) clearTimeout(saveTimer.current);
    await app.update();
    if (save) {
      info.status = Status.COMPLETED;
      await app.update();
      saved();
      nav.pop();
      return;
    }
    if (await isNetworkAvailable()) {
      ui.showLoading();
      const r = await submitBasicInformation(app, info);
      ui.hideLoading();
      if (isSuccess(r)) {
        await basicInfoSubmitted(app);
        ui.toast(t('basicInfo.submitted'));
        nav.pop();
      } else if (r.errorMessage) {
        ui.toast(r.errorMessage);
        if (isFormChangedRefusal(r.errorMessage)) await app.forms.refresh(ASSESSOR_BASIC_INFO, () => app.api.getFormDefinition(ASSESSOR_BASIC_INFO));
      }
    } else {
      ui.alert(
        t('basicInfo.offline.title'),
        t('basicInfo.offline.message'),
        [
          {
            text: t('common.ok'),
            onPress: async () => {
              info.status = Status.COMPLETED;
              await app.update();
              nav.pop();
            },
          },
        ],
        true,
      );
    }
  };

  const columnsOf = (key: string) => def.fields.find(x => x.key === key)?.columns ?? builtInColumns(key);

  const openRow = (type: 'product' | 'raw', rowId: string | null) =>
    nav.push('BasicInfoRow', {
      type,
      rowId,
      columns: columnsOf(type === 'product' ? 'productDetailsList' : 'rawMaterialsList'),
      onSubmit: (row: ProductDetails | RawMaterialDetails) =>
        change(
          b => {
            const list = (type === 'product' ? b.productDetailsList : b.rawMaterialsList) as Array<{ id: string }>;
            const next = list.some(x => x.id === row.id) ? list.map(x => (x.id === row.id ? row : x)) : [...list, row];
            if (type === 'product') b.productDetailsList = next as ProductDetails[];
            else b.rawMaterialsList = next as RawMaterialDetails[];
          },
          type === 'product' ? 'productDetailsList' : 'rawMaterialsList',
          true,
        ),
    });

  const renderField = (f: FormField, number: number) => {
    const label = plainLabel(f.label);
    const error = errors.get(f.key);
    const base: Base = { label, required: f.required, error, help: f.help, number };
    if (f.custom && f.type === 'rows') {
      // 2026-11-16: the Admin's repeating entries ("Add more"), photos captured as the Basic Information photos.
      return (
        <RowsFormField
          field={{ ...f, label: `${number}. ${label}` }}
          value={info.customAnswers?.[f.key]}
          onChange={v => change(b => (b.customAnswers = { ...(b.customAnswers ?? {}), [f.key]: v }), f.key, true)}
          error={error}
          capturer={rowsCapturer}
          store={app.photos}
          sourceOptions={src => (src === 'countries' ? countryNames() : [])}
        />
      );
    }
    if (f.custom) {
      return (
        <FormFieldControl
          field={f}
          label={label}
          number={number}
          value={info.customAnswers?.[f.key]}
          onChange={v => change(b => (b.customAnswers = { ...(b.customAnswers ?? {}), [f.key]: v }), f.key, f.type === 'photo')}
          error={error}
          sourceOptions={src => (src === 'countries' ? countryNames() : [])}
          capturer={rowsCapturer}
          store={app.photos}
        />
      );
    }
    switch (f.key) {
      case 'auditsConducted':
      case 'rawMaterialImported':
        return (
          <RadioPair
            {...base}
            value={info[f.key] ?? null}
            onChange={v => change(b => (b[f.key as 'auditsConducted'] = v), f.key, true)}
            testID={f.key === 'auditsConducted' ? 'audits' : 'raw-imported'}
          />
        );
      case 'productDetailsList':
        return (
          <RowList
            {...base}
            rows={info.productDetailsList}
            rowText={p => p.productName ?? t('basicInfo.productFallback')}
            addLabel={t('basicInfo.addProduct')}
            onAdd={() => openRow('product', null)}
            onEdit={row => openRow('product', row.id)}
            onDelete={row => change(b => (b.productDetailsList = b.productDetailsList.filter(p => p.id !== row.id)), f.key, true)}
            testID="products"
          />
        );
      case 'rawMaterialsList':
        return (
          <RowList
            {...base}
            rows={info.rawMaterialsList}
            rowText={m => m.rawMaterialName ?? t('basicInfo.rawFallback')}
            addLabel={t('basicInfo.addMaterial')}
            onAdd={() => openRow('raw', null)}
            onEdit={row => openRow('raw', row.id)}
            onDelete={row => change(b => (b.rawMaterialsList = b.rawMaterialsList.filter(m => m.id !== row.id)), f.key, true)}
            testID="raw-materials"
          />
        );
      case 'monthlyManufacturingCapacityUnits':
      case 'monthlyUtilizationUnits':
        return (
          <Select
            {...base}
            items={f.options?.length ? f.options : CAPACITY_UNITS}
            value={f.key === 'monthlyUtilizationUnits' ? str('monthlyManufacturingCapacityUnits') || str(f.key) : str(f.key)}
            onChange={v => setUnit(f.key, v)}
            locked={f.key === 'monthlyUtilizationUnits' ? t('basicInfo.utilizationNote') : undefined}
            testID={f.key === 'monthlyUtilizationUnits' ? 'util-units' : 'capacity-units'}
          />
        );
      case 'monthlyManufacturingCapacityValue':
      case 'monthlyUtilizationValue':
        return <TextBox {...base} value={str(f.key)} onChange={v => setValue(f.key, v)} numeric testID={f.key === 'monthlyUtilizationValue' ? 'util-value' : 'capacity-value'} />;
      case 'energySources':
        return (
          <CheckGroup
            {...base}
            options={f.options?.length ? f.options : ENERGY_SOURCES}
            value={info.energySources}
            onChange={v => change(b => (b.energySources = v), f.key, true)}
            error={error === REQUIRED ? '' : error}
            testID="energy"
          />
        );
      case 'domesticCustomers':
      case 'internationalCustomers':
      case 'outsourcedProcesses':
        return (
          <BulletList
            {...base}
            value={str(f.key)}
            onChange={v => setValue(f.key, v)}
            testID={{ domesticCustomers: 'domestic', internationalCustomers: 'international', outsourcedProcesses: 'outsourced' }[f.key]}
          />
        );
      default:
        return <FormFieldControl field={f} label={label} number={number} value={basicInfoValue(info, f)} onChange={v => setValue(f.key, v)} error={error} />;
    }
  };

  /** A unit drop-down and its value (2026-12-02: one card, value and unit side by side; two answers as before). */
  const renderPair = (unit: FormField, value: FormField, number: number) => {
    const unitError = errors.get(unit.key);
    const valueError = errors.get(value.key);
    const unitTest = unit.key === 'monthlyUtilizationUnits' ? 'util-units' : unit.key === 'monthlyManufacturingCapacityUnits' ? 'capacity-units' : `field-${unit.key}`;
    const valueTest = value.key === 'monthlyUtilizationValue' ? 'util-value' : value.key === 'monthlyManufacturingCapacityValue' ? 'capacity-value' : `field-${value.key}`;
    const items = unit.options?.length ? unit.options : CAPACITY_UNITS;
    const valueOf = (k: FormField) => (k.custom ? asText(info.customAnswers?.[k.key]) : str(k.key));
    const setOf = (k: FormField, v: string) => (k.custom ? change(b => (b.customAnswers = { ...(b.customAnswers ?? {}), [k.key]: v }), k.key) : setUnit(k.key, v));
    const utilization = unit.key === 'monthlyUtilizationUnits';
    return (
      <Labelled label={pairTitle(unit, value)} required={unit.required || value.required} help={value.help ?? unit.help} number={number} testID={`pair-${value.key}`}>
        <View style={styles.pairRow}>
          <View style={styles.pairCol}>
            <Text style={styles.smallLabel}>{t('basicInfo.value')}</Text>
            <TextBox value={valueOf(value)} onChange={v => setOf(value, v)} numeric={value.type !== 'decimal'} decimal={value.type === 'decimal'} maxLength={value.maxLength} error={valueError} testID={valueTest} />
          </View>
          <View style={styles.pairCol}>
            <Text style={styles.smallLabel}>{t('basicInfo.unit')}</Text>
            <Select
              items={items}
              value={utilization ? str('monthlyManufacturingCapacityUnits') || valueOf(unit) : valueOf(unit)}
              onChange={v => setOf(unit, v)}
              locked={utilization ? t('basicInfo.utilizationNote') : undefined}
              error={unitError}
              testID={unitTest}
            />
          </View>
        </View>
      </Labelled>
    );
  };

  // The visible questions in the form's order, numbered without gaps; a unit drop-down followed by its value is one card.
  const visible = def.fields.filter(f => isBasicInfoFieldShown(def, info, f));
  const cards: Array<{ fields: FormField[]; section: string | null }> = [];
  for (let i = 0; i < visible.length; i++) {
    const f = visible[i]!;
    const next = visible[i + 1];
    if (next && isUnitValuePair(f, next)) {
      cards.push({ fields: [f, next], section: f.section ?? null });
      i++;
    } else cards.push({ fields: [f], section: f.section ?? null });
  }
  const answeredOf = (f: FormField) => {
    const v = f.custom ? info.customAnswers?.[f.key] : basicInfoValue(info, f);
    return Array.isArray(v) ? v.length > 0 : v != null && String(v).trim() !== '';
  };
  const requiredCards = cards.filter(c => c.fields.some(f => f.required));
  const answered = requiredCards.filter(c => c.fields.filter(f => f.required).every(answeredOf)).length;

  const body: React.ReactNode[] = [];
  let section: string | null = null;
  cards.forEach((c, index) => {
    const f = c.fields[0]!;
    if (c.section !== section) {
      section = c.section;
      body.push(<SectionBand key={`band-${f.key}`} title={def.sections.find(s => s.key === c.section)?.label ?? def.name} />);
    }
    const hasError = c.fields.some(x => errors.has(x.key));
    body.push(
      <View key={f.key} style={[styles.card, hasError && styles.cardError]} testID={`card-${f.key}`}>
        {c.fields.length === 2 ? renderPair(c.fields[0]!, c.fields[1]!, index + 1) : renderField(f, index + 1)}
      </View>,
    );
  });

  return (
    <Page testID="basic-information">
      <HeroHeader title={t('basicInfo.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll keyboardShouldPersistTaps="handled" contentContainerStyle={styles.content}>
        <View style={styles.progressCard} testID="basic-progress">
          <View style={styles.progressHead}>
            <Text style={styles.progressText} testID="basic-answered">
              {t('basicInfo.answered', { Answered: answered, Total: requiredCards.length })}
            </Text>
            {savedAt ? (
              <Text style={styles.savedText} testID="basic-saved">
                {t('basicInfo.draftSaved', { Time: savedAt })}
              </Text>
            ) : null}
          </View>
          <View style={styles.track}>
            <View style={[styles.trackFill, { width: `${requiredCards.length ? Math.round((answered / requiredCards.length) * 100) : 0}%` }]} />
          </View>
        </View>
        {body}
      </ZScroll>
      <View style={[styles.bar, { paddingBottom: 12 + bottomInset }]} testID="basic-bar">
        <ZButton title={t('basicInfo.saveDraft')} variant="outline" onPress={() => onProceed(true)} style={styles.barButton} testID="basic-save" />
        <ZButton title={t('basicInfo.submitShort')} onPress={() => onProceed(false)} style={styles.barButton} testID="basic-submit" />
      </View>
    </Page>
  );
}

/** RowInfoFragment: the product or raw-material form over the basic information, with its "Submit". */
export function BasicInfoRowScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const insets = useSafeAreaInsets();
  const { params } = useRoute<{ type: 'product' | 'raw'; rowId: string | null; columns: FormField[]; onSubmit: (row: ProductDetails | RawMaterialDetails) => void }>();
  const capturer = useSaPhotoCapture();
  const t = useT();
  const info = app.details?.saBasicInformation;
  const columns = params.columns;
  const col = (key: string) => columns.find(c => c.key === key);
  const isProduct = params.type === 'product';

  const [product, setProduct] = useState<ProductDetails>(() => ({ ...(info?.productDetailsList.find(p => p.id === params.rowId) ?? { id: randomUuid() }) }));
  const [material, setMaterial] = useState<RawMaterialDetails>(() => ({ ...(info?.rawMaterialsList.find(m => m.id === params.rowId) ?? { id: randomUuid() }) }));
  const [errors, setErrors] = useState<Map<string, string>>(new Map());

  const submit = () => {
    const row = params.type === 'product' ? { ...product, productName: valueOrNull(product.productName ?? '') } : material;
    const e = rowErrors(columns, row as Record<string, unknown>);
    setErrors(e);
    if (e.size > 0) return ui.snackbar(t('basicInfo.row.allRequired'));
    params.onSubmit(row);
    nav.pop();
  };

  const labelled = (key: string, node: (c: FormField, base: Base) => React.ReactNode) => {
    const c = col(key);
    return c ? <React.Fragment key={key}>{node(c, { label: c.label, required: c.required, error: errors.get(key), help: c.help })}</React.Fragment> : null;
  };

  /**
   * PhotosField (capture, gallery / PDF pick, view, delete) under the photo's name. 2026-12-03 (the user): the name is a plain
   * heading; the card with a camera and "Tap Add to capture" looked like the capture button itself.
   */
  const photoField = (_c: FormField, base: Base, _captured: boolean, photos: React.ReactNode) => <Labelled {...base}>{photos}</Labelled>;

  return (
    <Page testID="basic-info-row">
      <HeroHeader title={t('basicInfo.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll keyboardShouldPersistTaps="handled" contentContainerStyle={[styles.content, { paddingBottom: 32 + insets.bottom }]}>
        <SectionBand title={isProduct ? t('basicInfo.row.productTitle') : t('basicInfo.row.rawTitle')} />
        <View style={styles.pad}>
          {isProduct ? (
            <>
              {labelled('productName', (_c, base) => (
                <TextBox {...base} value={product.productName ?? ''} onChange={v => setProduct(p => ({ ...p, productName: v }))} testID="product-name" />
              ))}
              {labelled('exported', (_c, base) => (
                <RadioPair {...base} value={product.exported ?? null} onChange={v => setProduct(p => ({ ...p, exported: v }))} testID="product-exported" />
              ))}
              {labelled('productPhoto', (c, base) =>
                photoField(
                  c,
                  base,
                  !!product.productPhoto,
                  <PhotosField
                    photos={product.productPhoto ? [product.productPhoto] : []}
                    onChange={list => setProduct(p => ({ ...p, productPhoto: list[0] ?? null }))}
                    capturer={capturer}
                    store={app.photos}
                    testID="product-photo"
                  />,
                ),
              )}
              {labelled('productDescriptionPhoto', (c, base) =>
                photoField(
                  c,
                  base,
                  !!product.productDescriptionPhoto,
                  <PhotosField
                    photos={product.productDescriptionPhoto ? [product.productDescriptionPhoto] : []}
                    onChange={list => setProduct(p => ({ ...p, productDescriptionPhoto: list[0] ?? null }))}
                    capturer={capturer}
                    store={app.photos}
                    allowPick
                    testID="product-description-photo"
                  />,
                ),
              )}
            </>
          ) : (
            <>
              {labelled('rawMaterialName', (_c, base) => (
                <TextBox {...base} value={material.rawMaterialName ?? ''} onChange={v => setMaterial(m => ({ ...m, rawMaterialName: valueOrNull(v) ?? v }))} testID="raw-name" />
              ))}
              {labelled('rawMaterialPercentage', (_c, base) => (
                <TextBox {...base} value={material.rawMaterialPercentage ?? ''} onChange={v => setMaterial(m => ({ ...m, rawMaterialPercentage: v }))} numeric percentage testID="raw-percentage" />
              ))}
              {labelled('countryName', (c, base) => (
                <MultiSelect
                  {...base}
                  items={c.options?.length ? c.options : countryNames()}
                  value={material.countryName ?? ''}
                  onChange={v => setMaterial(m => ({ ...m, countryName: v }))}
                  testID="raw-country"
                />
              ))}
            </>
          )}
          <ZButton title={isProduct ? t('basicInfo.row.saveProduct') : t('basicInfo.row.saveMaterial')} onPress={submit} style={styles.rowSubmit} testID="row-submit" />
        </View>
      </ZScroll>
    </Page>
  );
}

const styles = StyleSheet.create({
  content: { paddingTop: 12, paddingBottom: 24 },
  pad: { paddingHorizontal: 20 },
  band: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', backgroundColor: C.muted, height: 36, paddingHorizontal: 20, marginTop: 8, marginBottom: 12 },
  bandText: { fontSize: 11, fontWeight: '700', color: C.primary, letterSpacing: 1 },
  bandRight: { fontSize: 11, fontWeight: '700', color: C.tSecondary },
  field: { marginBottom: 14 },
  heading: { ...z.title, marginBottom: 8 },
  labelRow: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 8, gap: 10 },
  numberChip: { minWidth: 26, height: 26, borderRadius: 13, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 6 },
  numberText: { fontSize: 12, fontWeight: '800', color: C.primaryText },
  label: { flex: 1, fontSize: 13, fontWeight: '600', color: C.tPrimary, lineHeight: 18, paddingTop: 3 },
  labelError: { color: C.danger },
  star: { color: C.danger, fontSize: 12 },
  error: { color: C.danger, fontSize: 12, marginTop: 4 },
  help: { fontSize: 11, fontWeight: '500', color: C.tMuted, marginTop: -4, marginBottom: 8 },
  card: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, padding: 14, paddingBottom: 0, marginHorizontal: 16, marginBottom: 10 },
  cardError: { borderColor: C.danger },
  progressCard: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, padding: 14, marginHorizontal: 16, marginBottom: 4 },
  progressHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 6 },
  progressText: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  savedText: { fontSize: 11, fontWeight: '500', color: C.tMuted },
  track: { height: 4, borderRadius: 2, backgroundColor: C.muted, marginTop: 10, overflow: 'hidden' },
  trackFill: { height: 4, borderRadius: 2, backgroundColor: C.primary },
  pairRow: { flexDirection: 'row', gap: 10 },
  pairCol: { flex: 1 },
  smallLabel: { fontSize: 11, fontWeight: '600', color: C.tSecondary, marginBottom: 6 },
  // 2026-12-03 (the user: "both the buttons are overlapping"): Yes and No are two separate buttons with a gap.
  segments: { flexDirection: 'row', gap: 12, borderRadius: 10 },
  segment: { flex: 1, minHeight: 44, borderRadius: 10, alignItems: 'center', justifyContent: 'center', borderWidth: 1.5, borderColor: C.border, backgroundColor: C.surface },
  segmentOn: { backgroundColor: C.primaryBg, borderColor: C.primary },
  segmentText: { fontSize: 13, fontWeight: '600', color: C.tSecondary },
  segmentTextOn: { color: C.primaryText, fontWeight: '800' },
  addButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', minHeight: 44, borderRadius: 10, backgroundColor: C.primaryDark, marginTop: 4, gap: 6 },
  addButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  bar: { flexDirection: 'row', gap: 10, backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingTop: 12 },
  barButton: { flex: 1 },
  boxLocked: { backgroundColor: C.bg },
  box: { flexDirection: 'row', alignItems: 'center', minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, paddingHorizontal: 12 },
  voice: { alignSelf: 'flex-start', marginTop: 2, marginRight: -8 },
  voiceLine: { marginRight: -8 },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 6 },
  bulletDot: { width: 16, fontSize: 18, lineHeight: 44, color: C.primaryDark, fontWeight: '700' },
  bulletRemove: { marginLeft: 8, padding: 4 },
  bulletAdd: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', minHeight: 40, borderRadius: 10, borderWidth: 1, borderColor: C.primaryDark, backgroundColor: C.surface, gap: 6, marginTop: 2 },
  bulletAddText: { fontSize: 13, fontWeight: '700', color: C.primaryDark },
  boxFocused: { borderColor: C.primary },
  boxError: { borderColor: C.danger },
  input: { flex: 1, fontSize: 13, color: C.tPrimary, paddingVertical: 10 },
  inputMulti: { minHeight: 88, textAlignVertical: 'top' },
  counter: { fontSize: 11, color: C.tMuted, textAlign: 'right', marginTop: 4 },
  calendar: { marginRight: 10 },
  dropText: { flex: 1, fontSize: 13, color: C.tPrimary, paddingVertical: 10 },
  placeholder: { color: C.tMuted },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginBottom: 8 },
  chip: { height: 30, borderRadius: 15, paddingHorizontal: 12, backgroundColor: C.primaryBg, justifyContent: 'center' },
  chipText: { fontSize: 11, fontWeight: '600', color: C.primary },
  none: { fontSize: 11, color: C.tMuted, marginBottom: 8 },
  check: { flexDirection: 'row', alignItems: 'center', minHeight: 34, borderRadius: 17, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, paddingHorizontal: 12, gap: 6 },
  checkOn: { borderColor: C.primary, backgroundColor: C.primaryBg },
  checkText: { fontSize: 12, color: C.tPrimary },
  checkTextOn: { color: C.primaryDark, fontWeight: '700' },
  rowItem: { flexDirection: 'row', alignItems: 'center', minHeight: 48, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, paddingHorizontal: 12, marginBottom: 8 },
  rowIndex: { width: 24, height: 24, borderRadius: 12, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 10 },
  rowIndexText: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  rowText: { flex: 1, fontSize: 13, color: C.tPrimary },
  rowAction: { padding: 6, marginLeft: 4 },
  rowSubmit: { marginTop: 8 },
});
