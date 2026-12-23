import React, { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import {
  basicInfoValue,
  CustomFormField,
  decimalFilter,
  isAnswered,
  isBasicInfoFieldShown,
  isFormChangedRefusal,
  isNetworkAvailable,
  isSuccess,
  NUMERIC_MAX_LENGTH,
  numericFilter,
  stampFormAnswers,
  useFocusEffect,
  useNavigation,
  useRoute,
  useUi,
  validateBasicInformation,
  VoiceInputButton,
  withoutOwnPhotoFields,
  ZedTextInput,
  type FormDefinition,
  type FormField,
} from '@zed/shared';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { useT, type T } from '../content/texts';
import { basicInfoSubmitted, submitBasicInformation } from '../flows/submissions';
import { STANDARD_KEYS } from '../forms';
import {
  basicInfoSection as groupOf,
  newBasicInformation,
  normalizeBasicInformation,
  Status,
  updatedBasicInfoStatus,
  type BasicInformation,
} from '../models';
import { Badge, C, Card, HeroHeader, Page, ProgressBar, SectionLabel, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll, type IconName, type Tone } from '../ui/zed';

function useForm(app: SaApp): FormDefinition {
  useSyncExternalStore(
    l => app.forms.subscribe(l),
    () => app.forms.getRevision(),
  );
  // 2026-12-09: this app sends no photos with the basic information, so an Admin's own photo field is left out here
  // (not shown, counted or checked; submitted as unanswered, see stampFormAnswers below).
  // 2026-12-23: the form of the open case (its milestone's fields and sections).
  const full = app.forms.get(app.basicInfoForm);
  return useMemo(() => withoutOwnPhotoFields(full), [full]);
}

/** The draft (created the first time, as BasicInformationActivity.onCreate). */
function useBasicInformation(app: SaApp): BasicInformation {
  const d = app.details!;
  return useMemo(() => {
    if (d.saBasicInformation == null) d.saBasicInformation = newBasicInformation();
    return normalizeBasicInformation(d.saBasicInformation);
  }, [d]);
}

/** The sections that have fields to show (a section whose fields the Admin all disabled is left out). */
const shownSections = (def: FormDefinition) => def.sections.filter(s => def.fields.some(f => f.section === s.key));

/** A section's requirements (the fields shown for the answers so far) and how many of them are answered. */
function sectionProgress(def: FormDefinition, info: BasicInformation, section: string): { total: number; filled: number } {
  const fields = def.fields.filter(f => f.section === section && isBasicInfoFieldShown(def, info, f));
  return { total: fields.length, filled: fields.filter(f => isAnswered(basicInfoValue(info, f))).length };
}

const STATUS_TONES: Record<Status, Tone> = {
  [Status.TO_START]: 'neutral',
  [Status.IN_PROGRESS]: 'warning',
  [Status.COMPLETED]: 'success',
  [Status.SUBMITTED]: 'success',
};

/** The icon wells of the legacy groups (an Admin section of its own gets the clipboard). */
const SECTION_ICONS: Record<string, IconName> = {
  occupationalSafety: 'shield',
  measurementOfTimelyDelivery: 'calendar',
  plannedMaintenanceCalibration: 'settings',
  energyManagement: 'sync',
  environmentManagement: 'flag',
  humanResourceManagement: 'users',
  measurementAnalysis: 'clipboard',
  naturalResourcesManagement: 'map-pin',
  financialPerformance: 'document',
};

/** A text with a one / other wording by the count (`<key>.one`, `<key>.other`). */
const counted = (t: T, key: string, n: number, fields: Record<string, string | number>) => t(`${key}.${n === 1 ? 'one' : 'other'}`, fields);

/** The section's status chip (as stringStatus: Completed, Submitted, else Not completed). */
const statusLabel = (t: T, status: Status) =>
  status === Status.COMPLETED ? t('basicInfo.status.completed') : status === Status.SUBMITTED ? t('basicInfo.status.submitted') : t('basicInfo.status.notCompleted');

/** The summary band at the top of both pages: icon, title, line, progress. */
function Summary({ icon, title, line, value, testID }: { icon: IconName; title: string; line: string; value: number; testID?: string }) {
  return (
    <View style={styles.summary} testID={testID}>
      <View style={z.rowCenter}>
        <ZIcon name={icon} size={22} color={C.primaryDark} />
        <View style={styles.summaryText}>
          <Text style={styles.summaryTitle}>{title}</Text>
          <Text style={styles.summarySub}>{line}</Text>
        </View>
      </View>
      <View style={styles.summaryBar}>
        <ProgressBar value={value} />
      </View>
    </View>
  );
}

/** BACK + the primary action at the foot of the pages (the legacy NavigationFooter's test ids). */
function Footer({ title, onBack, onProceed, disabled, testID }: { title: string; onBack: () => void; onProceed: () => void; disabled?: boolean; testID: string }) {
  // Clear of the phone's navigation bar (none above the keyboard).
  const bottom = useBottomInset();
  const t = useT();
  return (
    <View style={[styles.footer, { paddingBottom: 12 + bottom }]} testID={testID}>
      <ZButton title={t('common.back')} variant="ghost" onPress={onBack} style={styles.footerBack} testID={`${testID}-back`} />
      <ZButton title={title} onPress={onProceed} disabled={disabled} style={styles.footerProceed} testID={`${testID}-proceed`} />
    </View>
  );
}

/**
 * BasicInformationActivity: the groups (the sections of the Admin's form, docs/mobile/APP-FORMS.md
 * `consultant.basicInfo`) with their status and requirements captured; Submit once all are completed submits them
 * (SubmitBasicInformation).
 */
export function BasicInformationScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const def = useForm(app);
  const info = useBasicInformation(app);
  const t = useT();
  const [, rerender] = useState(0);

  useEffect(() => {
    isNetworkAvailable()
      .then(online => (online ? app.refreshBasicInfoForm() : undefined))
      .catch(() => undefined);
    // onPause: the overall status is refreshed and saved.
    return () => {
      updatedBasicInfoStatus(info);
      app.update();
    };
  }, [app, info]);

  useFocusEffect(useCallback(() => rerender(x => x + 1), []));

  const sections = shownSections(def);
  info.shownSections = sections.map(s => s.key);
  const allCompleted = sections.every(s => groupOf(info, s.key).status.status === Status.COMPLETED);
  const completed = sections.filter(s => groupOf(info, s.key).status.status === Status.COMPLETED).length;
  const progress = sections.map(s => sectionProgress(def, info, s.key));
  const requirements = progress.reduce((n, p) => n + p.total, 0);

  const onProceed = async () => {
    if (validateBasicInformation(def, info).size > 0) return ui.toast(t('basicInfo.dataError'));
    stampFormAnswers(app.forms.get(app.basicInfoForm), info, STANDARD_KEYS);
    await app.update();
    info.status = Status.COMPLETED;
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
        if (isFormChangedRefusal(r.errorMessage)) await app.refreshBasicInfoForm();
      }
    } else {
      ui.alert(
        t('basicInfo.savedLocally.title'),
        t('basicInfo.savedLocally.text'),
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
        false,
      );
    }
  };

  return (
    <Page testID="basic-information">
      <HeroHeader title={t('basicInfo.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={z.screenPad}>
        <Summary
          icon="clipboard"
          title={t('basicInfo.summary', { Completed: completed, Count: sections.length })}
          line={counted(t, 'basicInfo.summaryLine', requirements, { Count: requirements })}
          value={sections.length ? completed / sections.length : 0}
          testID="basic-summary"
        />
        {sections.length > 0 && allCompleted ? <Strip text={t('basicInfo.allCaptured', { Count: sections.length })} tone="success" icon="check" /> : null}
        <SectionLabel label={t('basicInfo.sections')} />
        {sections.map((s, i) => {
          const status = groupOf(info, s.key).status.status ?? Status.TO_START;
          const { total, filled } = progress[i]!;
          const done = status === Status.COMPLETED || status === Status.SUBMITTED;
          return (
            <Card
              key={s.key}
              style={styles.row}
              // 2026-12-04 (audit L7): opening a section keeps its status; a change in it marks it in progress.
              onPress={() => nav.push('BasicInfoSection', { section: s.key })}
              testID={`basic-section-${s.key}`}
            >
              <View style={styles.well}>
                <ZIcon name={SECTION_ICONS[s.key] ?? 'clipboard'} size={20} color={C.primaryDark} />
              </View>
              <View style={styles.rowText}>
                <Text style={styles.rowTitle}>
                  {s.label}
                </Text>
                <View style={styles.rowMeta}>
                  <Text style={styles.rowSub}>{counted(t, 'basicInfo.requirementCount', total, { Count: total })}</Text>
                  <Badge label={statusLabel(t, status)} tone={STATUS_TONES[status]} small testID={`basic-status-${s.key}`} />
                </View>
              </View>
              <View style={[styles.pill, done && styles.pillDone]} testID={`basic-count-${s.key}`}>
                <Text style={[styles.pillText, done && styles.pillTextDone]}>{`${filled}/${total}`}</Text>
                <ZIcon name="chevron-right" size={14} color={done ? C.tInverse : C.primaryDark} />
              </View>
            </Card>
          );
        })}
      </ZScroll>
      <Footer title={t('common.submit')} onBack={() => nav.pop()} onProceed={onProceed} disabled={!allCompleted} testID="basic-footer" />
    </Page>
  );
}

/** Sets the answer at a property path (`energyManagement.solar.unit`), creating the objects on the way. */
function setAtPath(obj: Record<string, unknown>, path: string, value: unknown) {
  const parts = path.split('.');
  let cur = obj;
  for (const part of parts.slice(0, -1)) {
    if (cur[part] == null || typeof cur[part] !== 'object') cur[part] = {};
    cur = cur[part] as Record<string, unknown>;
  }
  cur[parts[parts.length - 1]!] = value;
}

/** 2026-12-04 (approved design): the longest text of a "Measures Taken" box. */
export const BASIC_TEXT_LIMIT = 500;

/**
 * The unit chip of a number box, taken from the label's own wording (an Admin text each): "(Kg/Month)", "(Kg)", "(Litres)",
 * "(dB)", "%", "Rupees in Lakhs", a cost in rupees, a count ("No. of …", "Number of …"); null when the label names none.
 */
export function unitTextKey(f: Pick<FormField, 'label' | 'type'>): string | null {
  if (f.type !== 'number' && f.type !== 'decimal') return null;
  const label = f.label ?? '';
  if (/rupees\s+in\s+lakhs?/i.test(label)) return 'basicInfo.unit.rupeesLakh';
  if (/\(\s*kg\s*\/\s*month\s*\)/i.test(label)) return 'basicInfo.unit.kgPerMonth';
  if (/\(\s*kg\s*\)/i.test(label)) return 'basicInfo.unit.kg';
  if (/\(\s*litres?\s*\)/i.test(label)) return 'basicInfo.unit.litres';
  if (/\(\s*db\s*\)/i.test(label)) return 'basicInfo.unit.decibel';
  if (label.includes('%')) return 'basicInfo.unit.percent';
  if (/\bcost\b/i.test(label)) return 'basicInfo.unit.rupees';
  if (/^\s*(no\.|number)\s+of\b/i.test(label)) return 'basicInfo.unit.count';
  return null;
}

/** The parent path of a field key (`energyManagement.solar` of `energyManagement.solar.unit`); null for a top-level answer. */
const parentPath = (f: FormField) => {
  if (f.custom) return null;
  const parts = f.key.split('.');
  return parts.length > 2 ? parts.slice(0, -1).join('.') : null;
};

/**
 * The blocks of a section in order: a heading over the fields of one object (an energy source: Unit and % of total
 * consumption) is one group card; any other field is a card of its own (a heading on it becomes a sub-section label).
 */
type Block = { kind: 'group'; heading: string; index: number; fields: FormField[] } | { kind: 'single'; field: FormField };
function sectionBlocks(fields: FormField[]): Block[] {
  const blocks: Block[] = [];
  let groups = 0;
  for (const f of fields) {
    const last = blocks[blocks.length - 1];
    const parent = parentPath(f);
    if (!f.heading && parent && last?.kind === 'group' && parentPath(last.fields[0]!) === parent) last.fields.push(f);
    else if (f.heading && parent) blocks.push({ kind: 'group', heading: f.heading, index: groups++, fields: [f] });
    else blocks.push({ kind: 'single', field: f });
  }
  return blocks;
}

const asText = (v: unknown) => (v == null ? '' : Array.isArray(v) ? v.join(', ') : String(v));

/** An amount in rupees with Indian grouping: 865000 -> "8,65,000". */
export function indianAmount(n: number): string {
  const [whole, part] = String(Math.round(Math.abs(n) * 100) / 100).split('.');
  const grouped = whole!.length > 3 ? whole!.slice(0, -3).replace(/\B(?=(\d{2})+$)/g, ',') + ',' + whole!.slice(-3) : whole!;
  return `${n < 0 ? '-' : ''}${grouped}${part ? '.' + part : ''}`;
}

/** 2026-12-23: the savings of a section added up; null without a savings field. */
export function savingsTotal(fields: FormField[], valueOf: (f: FormField) => unknown): number | null {
  const savings = fields.filter(f => f.saving);
  if (savings.length === 0) return null;
  return savings.reduce((sum, f) => sum + (Number(asText(valueOf(f)).replace(/,/g, '')) || 0), 0);
}

/** The label of a requirement, wrapped, with a red star when it is mandatory. */
function RequirementLabel({ field, small }: { field: FormField; small?: boolean }) {
  return (
    <Text style={small ? styles.cellLabel : styles.reqLabel}>
      {field.label}
      {field.required ? <Text style={styles.star}> *</Text> : null}
    </Text>
  );
}

/** The number badge of a requirement card; a green check once it is answered. */
function NumberBadge({ n, done, id }: { n: number; done: boolean; id: string }) {
  const t = useT();
  return done ? (
    <View style={[styles.num, styles.numDone]} testID={`requirement-${id}-check`} accessibilityLabel={t('basicInfo.section.captured')}>
      <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} />
    </View>
  ) : (
    <View style={styles.num}>
      <Text style={styles.numText} testID={`requirement-${id}-number`}>
        {String(n)}
      </Text>
    </View>
  );
}

/**
 * The input of a requirement: a number / text box with its unit chip at the right end, the "Measures Taken" box (multi-line,
 * voice typing, n/500), else the shared control of the Admin's field type (drop-down, date, ...).
 */
function RequirementInput({ field, value, onChange, error, inGroup }: { field: FormField; value: unknown; onChange: (v: unknown) => void; error: string | null; inGroup?: boolean }) {
  const t = useT();
  const text = asText(value);
  const id = `field-${field.key}`;
  if (field.type === 'text' && !inGroup) {
    const limit = field.maxLength ?? BASIC_TEXT_LIMIT;
    const change = (v: string) => onChange(v.slice(0, limit));
    return (
      <View>
        <View style={[styles.input, styles.inputMulti, error ? styles.inputError : null]}>
          <ZedTextInput
            value={text}
            onChangeText={change}
            multiline
            maxLength={limit}
            autoCapitalize="sentences"
            placeholder={t('basicInfo.section.textPlaceholder')}
            placeholderTextColor={C.tMuted}
            style={[styles.inputText, styles.multiText]}
            testID={id}
          />
          <VoiceInputButton value={text} onChangeText={change} maxLength={limit} style={styles.voice} testID={id} />
        </View>
        <Text style={styles.counter} testID={`requirement-${field.key}-counter`}>{`${text.length}/${limit}`}</Text>
      </View>
    );
  }
  if (field.type === 'number' || field.type === 'decimal' || field.type === 'text') {
    const unitKey = field.saving ? null : unitTextKey(field);
    const unit = unitKey ? t(unitKey) : '';
    const numeric = field.type === 'number';
    const decimal = field.type === 'decimal';
    return (
      <View style={[styles.input, error ? styles.inputError : null]}>
        {field.saving ? (
          <Text style={styles.rupee} testID={`requirement-${field.key}-rupee`}>
            {t('basicInfo.unit.rupeeSign')}
          </Text>
        ) : null}
        <ZedTextInput
          value={text}
          onChangeText={v => onChange(numeric ? numericFilter(v) : decimal ? decimalFilter(v) : v)}
          keyboardType={numeric ? 'number-pad' : decimal ? 'decimal-pad' : 'default'}
          maxLength={field.maxLength ?? (numeric ? NUMERIC_MAX_LENGTH : undefined)}
          autoCapitalize={numeric || decimal ? 'none' : 'words'}
          style={styles.inputText}
          testID={id}
        />
        {/* 2026-12-14 (the product owner): voice typing in every text box that is not a number. */}
        {field.type === 'text' ? (
          <VoiceInputButton value={text} onChangeText={v => onChange(field.maxLength ? v.slice(0, field.maxLength) : v)} maxLength={field.maxLength ?? null} testID={id} />
        ) : null}
        {unit ? (
          <View style={styles.unit}>
            <Text style={styles.unitText} testID={`requirement-${field.key}-unit`}>
              {unit}
            </Text>
          </View>
        ) : null}
      </View>
    );
  }
  return <CustomFormField field={{ ...field, heading: null }} label="" value={value ?? ''} onChange={onChange} error={error} testID={id} />;
}

/** Whether the shared control draws its own error (the fallback field types). */
const ownError = (f: FormField) => !['number', 'decimal', 'text'].includes(f.type);

/**
 * The group's fragment (OccupationalSafetyFragment, EnergyManagementFragment, ...): the summary, one card per requirement
 * (number badge, label, input) and one card per energy source (Unit + % of total consumption), BACK and SAVE SECTION (the
 * fields left empty are marked "Required"; valid -> completed). 2026-12-04: the approved design, in the app's own colours.
 */
export function BasicInfoSectionScreen() {
  const app = useSa();
  const nav = useNavigation();
  const { params } = useRoute<{ section: string }>();
  const def = useForm(app);
  const info = useBasicInformation(app);
  const t = useT();
  const section = def.sections.find(s => s.key === params.section);
  const fields = def.fields.filter(f => f.section === params.section);
  const [errors, setErrors] = useState<Map<string, string>>(new Map());
  const [, rerender] = useState(0);
  const saveTimer = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(
    () => () => {
      if (saveTimer.current) clearTimeout(saveTimer.current);
    },
    [],
  );

  const setValue = (f: FormField, v: unknown) => {
    if (f.custom) info.customAnswers = { ...(info.customAnswers ?? {}), [f.key]: v };
    else setAtPath(info as unknown as Record<string, unknown>, f.key, v === '' ? null : v);
    // A change re-opens the section until it is saved (one already submitted keeps that status).
    const group = groupOf(info, params.section);
    if (group.status.status !== Status.SUBMITTED) group.status.status = Status.IN_PROGRESS;
    if (errors.has(f.key)) {
      const e = new Map(errors);
      e.delete(f.key);
      setErrors(e);
    }
    rerender(x => x + 1);
    if (saveTimer.current) clearTimeout(saveTimer.current);
    saveTimer.current = setTimeout(() => app.update(), 500);
  };

  const proceed = async () => {
    const sectionDef: FormDefinition = { ...def, fields };
    const e = validateBasicInformation(sectionDef, info);
    setErrors(e);
    if (e.size > 0) return;
    const group = groupOf(info, params.section);
    if (group.status.status !== Status.SUBMITTED) group.status.status = Status.COMPLETED;
    if (saveTimer.current) clearTimeout(saveTimer.current);
    await app.update();
    nav.pop();
  };

  const { total, filled } = sectionProgress(def, info, params.section);
  const shown = (f: FormField) => isBasicInfoFieldShown(def, info, f);
  const answered = (f: FormField) => isAnswered(basicInfoValue(info, f));
  const errorOf = (f: FormField) => errors.get(f.key) ?? null;
  let number = 0;
  const savings = savingsTotal(fields.filter(shown), f => basicInfoValue(info, f));

  return (
    <Page testID="basic-info-section">
      <HeroHeader title={section?.label ?? t('basicInfo.title')} subtitle={t('basicInfo.section.subtitle', { ZedId: app.zedId ?? '' })} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, styles.sectionPad]} keyboardShouldPersistTaps="handled">
        <Summary
          icon={SECTION_ICONS[params.section] ?? 'clipboard'}
          title={counted(t, 'basicInfo.section.progress', total, { Filled: filled, Count: total })}
          line={fields.every(f => f.required) ? t('basicInfo.section.mandatory') : ''}
          value={total ? filled / total : 0}
          testID="section-summary"
        />
        {section?.help ? <Strip text={section.help} tone="info" icon="info" /> : null}
        {total > 0 && filled === 0 ? (
          <Strip title={t('basicInfo.section.emptyTitle')} text={t('basicInfo.section.emptyText')} tone="warning" icon="info" />
        ) : total > 0 && filled === total ? (
          <Strip text={t('basicInfo.section.allCaptured')} tone="success" icon="check" />
        ) : null}
        <SectionLabel label={t('basicInfo.section.requirements')} />
        {sectionBlocks(fields).map(b => {
          if (b.kind === 'group') {
            const members = b.fields.filter(shown);
            if (members.length === 0) return null;
            const done = members.filter(answered).length;
            const complete = done === members.length;
            return (
              <Card key={`group-${b.index}`} style={styles.group} testID={`group-${b.index}`}>
                <View style={styles.groupHead}>
                  <Text style={styles.groupTitle}>{b.heading}</Text>
                  {complete ? (
                    <View style={[styles.num, styles.numDone]} testID={`group-${b.index}-check`} accessibilityLabel={t('basicInfo.section.captured')}>
                      <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} />
                    </View>
                  ) : (
                    <View style={styles.groupCountPill}>
                      <Text style={styles.groupCount} testID={`group-${b.index}-count`}>
                        {t('basicInfo.section.groupCount', { Filled: done, Count: members.length })}
                      </Text>
                    </View>
                  )}
                </View>
                <View style={styles.groupRow}>
                  {members.map(f => (
                    <View key={f.key} style={styles.groupCell} testID={`requirement-${f.key}`}>
                      <RequirementLabel field={f} small />
                      <RequirementInput field={f} value={basicInfoValue(info, f)} onChange={v => setValue(f, v)} error={errorOf(f)} inGroup />
                      {errorOf(f) && !ownError(f) ? <Text style={styles.error}>{errorOf(f)}</Text> : null}
                    </View>
                  ))}
                </View>
              </Card>
            );
          }
          const f = b.field;
          if (!shown(f)) return null;
          number += 1;
          return (
            <React.Fragment key={f.key}>
              {f.heading ? <SectionLabel label={f.heading} brand style={styles.heading} /> : null}
              <Card style={[styles.req, errorOf(f) ? styles.reqError : null]} testID={`requirement-${f.key}`}>
                <View style={styles.reqHead}>
                  <NumberBadge n={number} done={answered(f)} id={f.key} />
                  <RequirementLabel field={f} />
                </View>
                <RequirementInput field={f} value={basicInfoValue(info, f)} onChange={v => setValue(f, v)} error={errorOf(f)} />
                {errorOf(f) && !ownError(f) ? <Text style={styles.error}>{errorOf(f)}</Text> : null}
              </Card>
            </React.Fragment>
          );
        })}
        {savings != null ? (
          <View style={styles.total} testID="savings-total">
            <Text style={styles.totalLabel}>{t('basicInfo.section.savingsTotal')}</Text>
            <Text style={styles.totalValue}>{`${t('basicInfo.unit.rupeeSign')} ${indianAmount(savings)}`}</Text>
          </View>
        ) : null}
      </ZScroll>
      <Footer title={t('basicInfo.section.save')} onBack={() => nav.pop()} onProceed={proceed} testID="section-footer" />
    </Page>
  );
}

const styles = StyleSheet.create({
  summary: { backgroundColor: C.primaryBg, borderRadius: 12, padding: 16, marginBottom: 12 },
  summaryText: { flex: 1, marginLeft: 14 },
  summaryTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  summarySub: { fontSize: 11, color: C.tSecondary, marginTop: 3 },
  summaryBar: { marginTop: 12 },
  row: { flexDirection: 'row', alignItems: 'center', paddingVertical: 12, paddingHorizontal: 14, marginBottom: 8, borderRadius: 12, borderWidth: 1, borderColor: C.border },
  well: { width: 36, height: 36, borderRadius: 9, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  rowText: { flex: 1, marginRight: 8 },
  rowTitle: { fontSize: 13.5, fontWeight: '700', color: C.tPrimary },
  rowMeta: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 4 },
  rowSub: { fontSize: 11, color: C.tSecondary },
  pill: { flexDirection: 'row', alignItems: 'center', height: 26, borderRadius: 8, paddingLeft: 10, paddingRight: 6, backgroundColor: C.primaryBg, gap: 4 },
  pillDone: { backgroundColor: C.primary },
  pillText: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  pillTextDone: { color: C.tInverse },
  heading: { marginTop: 14 },
  sectionPad: { paddingBottom: 40 },
  req: { padding: 14, marginBottom: 10, borderRadius: 12, borderWidth: 1, borderColor: C.border, elevation: 1, shadowOpacity: 0.08 },
  reqError: { borderColor: C.danger },
  reqHead: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 10 },
  reqLabel: { flex: 1, fontSize: 13.5, fontWeight: '600', color: C.tPrimary, marginLeft: 10, marginTop: 2 },
  cellLabel: { fontSize: 11.5, fontWeight: '600', color: C.tSecondary, marginBottom: 6 },
  star: { color: C.danger, fontWeight: '700' },
  num: { width: 24, height: 24, borderRadius: 12, backgroundColor: C.primaryBg, borderWidth: 1, borderColor: C.primaryEdge, alignItems: 'center', justifyContent: 'center' },
  numDone: { backgroundColor: C.success, borderColor: C.success },
  numText: { fontSize: 11, fontWeight: '800', color: C.primaryDark },
  input: { flexDirection: 'row', alignItems: 'center', minHeight: 46, borderWidth: 1, borderColor: C.border, borderRadius: 10, backgroundColor: C.surface, paddingLeft: 12, paddingRight: 6 },
  inputMulti: { alignItems: 'flex-start', paddingRight: 4 },
  inputError: { borderColor: C.danger },
  inputText: { flex: 1, fontSize: 15, color: C.tPrimary, paddingVertical: 10 },
  multiText: { minHeight: 96, textAlignVertical: 'top' },
  voice: { marginTop: 2 },
  unit: { flexShrink: 0, maxWidth: '50%', marginLeft: 6, borderRadius: 7, paddingHorizontal: 8, paddingVertical: 4, backgroundColor: C.muted },
  unitText: { fontSize: 11.5, fontWeight: '700', color: C.tMuted, textAlign: 'center' },
  rupee: { fontSize: 15, fontWeight: '700', color: C.tSecondary, marginRight: 6 },
  total: { flexDirection: 'row', alignItems: 'center', gap: 12, borderRadius: 12, padding: 14, marginBottom: 10, backgroundColor: C.primaryBg, borderWidth: 1, borderColor: C.primaryEdge },
  totalLabel: { flex: 1, fontSize: 13.5, fontWeight: '700', color: C.tPrimary },
  totalValue: { flexShrink: 1, fontSize: 16, fontWeight: '800', color: C.primaryDark, textAlign: 'right' },
  counter: { fontSize: 11, color: C.tMuted, textAlign: 'right', marginTop: 4 },
  error: { color: C.danger, fontSize: 12, fontWeight: '600', marginTop: 4 },
  group: { padding: 0, marginBottom: 10, borderRadius: 12, borderWidth: 1, borderColor: C.border, overflow: 'hidden', elevation: 1, shadowOpacity: 0.08 },
  groupHead: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.primaryBg, paddingHorizontal: 14, paddingVertical: 10 },
  groupTitle: { flex: 1, fontSize: 13.5, fontWeight: '700', color: C.primaryDark },
  groupCountPill: { borderRadius: 10, paddingHorizontal: 8, paddingVertical: 3, backgroundColor: C.surface, borderWidth: 1, borderColor: C.primaryEdge },
  groupCount: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  groupRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 10, padding: 14 },
  groupCell: { flexGrow: 1, flexBasis: '40%', minWidth: 120 },
  footer: { flexDirection: 'row', gap: 8, paddingHorizontal: 16, paddingTop: 12, backgroundColor: C.surface, borderTopWidth: 1, borderTopColor: C.border },
  footerBack: { flex: 36 },
  footerProceed: { flex: 64 },
});
