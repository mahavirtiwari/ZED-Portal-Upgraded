/**
 * New (2026-12-03, the product owner approved the Feedback module): the unit's feedback in the app.
 *  - FeedbackHomeCard: the Dashboard's "Your feedback" card while steps wait for an answer (assessment completed, certificate
 *    issued, handholding milestone, surveillance, incentive paid); it opens the answer screen.
 *  - FeedbackScreen: one card per step; Submit or "Not now" (the card can still be answered on the web or from the mail's link).
 *    2026-12-09 (the user: "create a section for feedback form where we can customize the fields"): the card is the step's form
 *    of the Admin, question by question: 1 to 5 stars, Yes / No, one choice, several choices or a comment, required or optional.
 *    No tickets (the user: "It is not an ticketing system"): the My Feedback screen is gone; the menu item opens this screen.
 *    2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given. Please keep
 *    the same for the app also, note at what stage he has given the feedback"; approved design): two tabs, "To give" (the forms
 *    still to answer, those put off with "Not now" too) and "Given" (the feedback given, read only); each names the stage it was
 *    asked at. The form opens on its own with its buttons fixed at the bottom: the module, the stage, a bar of the required
 *    questions, numbered questions (red * required), stars with their word, Yes / No as a switch, choices as pills.
 * The same as the web (MSME Feedback page). Every wording is an Admin text (app.msme.feedback.*).
 */
import React, { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  colors,
  dimens,
  GradientFill,
  Icon,
  isAppTokenRefused,
  isNetworkError,
  isSuccess,
  OutlinedButton,
  OutlinedInput,
  ScreenFrame,
  useBackHandler,
  useFocusEffect,
  useNavigation,
  ZedButton,
  type BaseServiceResponse,
  type IconDefinition,
} from '@zed/shared';
import { useMsme } from '../app/context';
import { plainText } from '../components/documents';
import {
  answersProblem,
  channelText,
  cleanAnswers,
  dayOf,
  formOf,
  moduleOf,
  moduleText,
  stageForm,
  stageTitle,
  starWords,
  useFeedbackTexts,
  type FeedbackAnswers,
  type FeedbackField,
  type FeedbackItem,
  type FeedbackT,
  type GivenAnswer,
  type GivenFeedback,
} from '../feedback';

const SIGN_IN_AGAIN = 'app.msme.documents.signInAgain';

const STAR: IconDefinition = {
  width: 30,
  height: 30,
  viewBox: [0, 0, 24, 24],
  paths: [{ d: 'M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.3l-5.9 3.3 1.3-6.6-4.9-4.6 6.6-.8z', fill: '#DFE7E8', stroke: '#B7C6C8', strokeWidth: 1 }],
};
const STAR_ON: IconDefinition = { ...STAR, paths: [{ ...STAR.paths[0]!, fill: '#F2B33D', stroke: '#D99A22' }] };

/** The message of a failed call: a refused sign-in, no network, or the server's own words. */
function failure(t: FeedbackT, app: ReturnType<typeof useMsme>, e: unknown): string {
  if (isAppTokenRefused(e)) return plainText(app, SIGN_IN_AGAIN);
  return isNetworkError(e) ? t('error.offline') : t('error.failed');
}

// ----------------------------------------------------------------------------------------------------- the home card

/** The Dashboard's card: shown only while feedback is waiting (asked each time the Dashboard shows; a failure shows nothing). */
export function FeedbackHomeCard() {
  const app = useMsme();
  const nav = useNavigation();
  const t = useFeedbackTexts();
  const [count, setCount] = useState(0);

  useFocusEffect(
    useCallback(() => {
      let live = true;
      const user = app.loginId;
      if (user)
        app.api
          .getFeedback(user)
          .then(r => live && setCount(isSuccess(r) ? (r.pending ?? []).length : 0))
          .catch(() => live && setCount(0));
      return () => {
        live = false;
      };
    }, [app]),
  );

  if (!count) return null;
  return (
    <Pressable style={styles.homeCard} onPress={() => nav.push('Feedback')} testID="dashboard-feedback">
      <GradientFill from="#F5C66A" to="#D99A22" angle="diagonal" radius={8} />
      <Text style={styles.homeTitle}>{t('home.title')}</Text>
      <Text style={styles.homeText}>{t('home.text', { Count: count })}</Text>
    </Pressable>
  );
}

// ------------------------------------------------------------------------------------------------- shared pieces

/** The module's chip (a tint per module). */
function ModuleChip({ t, module }: { t: FeedbackT; module: string | null | undefined }) {
  const tint = MODULE_TINT[module ?? 'Certification'] ?? MODULE_TINT.Certification!;
  return <Text style={[styles.chip, { backgroundColor: tint[0], color: tint[1] }]}>{moduleText(t, module)}</Text>;
}

const MODULE_TINT: Record<string, [string, string]> = {
  Certification: ['#E3F0EF', '#1E5F63'],
  Handholding: ['#ECE6F6', '#5A3F8C'],
  Surveillance: ['#E4EDF9', '#2B5A92'],
  Incentives: ['#FBEEDD', '#8A5A00'],
};

function Stars({ n, size = 16 }: { n: number; size?: number }) {
  return (
    <Text style={[styles.starRow, { fontSize: size }]} accessibilityLabel={`${n}/5`}>
      {[1, 2, 3, 4, 5].map(s => (
        <Text key={s} style={s <= n ? styles.starOn : styles.starOff}>
          ★
        </Text>
      ))}
    </Text>
  );
}

function Num({ n }: { n: number }) {
  return <Text style={styles.num}>{n}</Text>;
}

// ---------------------------------------------------------------------------------------------------- the form

function FeedbackForm({
  item,
  t,
  busy,
  error,
  onSend,
  onSkip,
}: {
  item: FeedbackItem;
  t: FeedbackT;
  busy: boolean;
  error: string | null;
  onSend: (answers: FeedbackAnswers) => void;
  onSkip: () => void;
}) {
  const [answers, setAnswers] = useState<FeedbackAnswers>({});
  const [note, setNote] = useState<string | null>(null);
  const fields = formOf(t, item);
  const form = stageForm(t, item);
  const id = `feedback-${item.id}`;
  const set = (key: string, v: number | string | string[]) => setAnswers(a => ({ ...a, [key]: v }));
  const required = fields.filter(f => f.required);
  const done = required.filter(f => {
    const v = answers[f.key];
    return Array.isArray(v) ? v.length > 0 : typeof v === 'number' ? v > 0 : typeof v === 'string' && v.trim().length > 0;
  }).length;

  const send = () => {
    const problem = answersProblem(t, fields, answers);
    if (problem) return setNote(problem);
    setNote(null);
    onSend(cleanAnswers(answers));
  };

  return (
    <View style={styles.fill} testID={id}>
      <ScrollView contentContainerStyle={styles.page} keyboardShouldPersistTaps="handled">
        <ModuleChip t={t} module={moduleOf(item)} />
        <Text style={styles.title}>{stageTitle(t, item)}</Text>
        <Text style={styles.meta}>{[form, t('list.asked', { Date: dayOf(item.createdOn) })].filter(Boolean).join('  ·  ')}</Text>
        {required.length ? (
          <View style={styles.progress} testID={`${id}-progress`}>
            <View style={styles.bar}>
              <View style={[styles.barFill, { width: `${(done / required.length) * 100}%` }]} />
            </View>
            <Text style={styles.progressText}>{t('card.progress', { Done: done, Total: required.length })}</Text>
          </View>
        ) : null}
        {fields.map((f, i) => (
          <FeedbackQuestion key={f.key} n={i + 1} field={f} value={answers[f.key]} t={t} testID={`${id}-${f.key}`} onChange={v => set(f.key, v)} />
        ))}
        {note || error ? <Text style={styles.error}>{note || error}</Text> : null}
      </ScrollView>
      <View style={styles.footer}>
        {item.status !== 'Skipped' ? (
          <OutlinedButton title={t('card.skip')} onPress={() => !busy && onSkip()} style={styles.footButton} testID={`${id}-skip`} />
        ) : null}
        <ZedButton title={t('card.submit')} onPress={send} disabled={busy} allCaps={false} style={styles.footButton} testID={`${id}-submit`} />
      </View>
    </View>
  );
}

/** One question of the form, by its type. */
function FeedbackQuestion({
  n,
  field,
  value,
  t,
  testID,
  onChange,
}: {
  n: number;
  field: FeedbackField;
  value: number | string | string[] | undefined;
  t: FeedbackT;
  testID: string;
  onChange: (v: number | string | string[]) => void;
}) {
  const stars = typeof value === 'number' ? value : 0;
  const text = typeof value === 'string' ? value : '';
  const picked = Array.isArray(value) ? value : [];
  return (
    <View style={styles.question} testID={testID}>
      <View style={styles.qRow}>
        <Num n={n} />
        <Text style={styles.questionText}>
          {field.label}
          {field.required ? <Text style={styles.req}> *</Text> : <Text style={styles.optional}>{'  ' + t('card.optional')}</Text>}
        </Text>
      </View>
      {field.type === 'rating' ? (
        <View>
          <View style={styles.stars} accessibilityRole="radiogroup">
            {[1, 2, 3, 4, 5].map(s => (
              <Pressable
                key={s}
                onPress={() => onChange(s)}
                hitSlop={4}
                style={[styles.starBox, s <= stars && styles.starBoxOn]}
                accessibilityRole="radio"
                accessibilityState={{ checked: stars === s }}
                accessibilityLabel={t('card.starLabel', { Count: s })}
                testID={`${testID}-star-${s}`}>
                <Icon icon={s <= stars ? STAR_ON : STAR} />
              </Pressable>
            ))}
          </View>
          {stars ? <Text style={styles.starWords}>{starWords(t, stars)}</Text> : null}
        </View>
      ) : field.type === 'yesno' ? (
        <View style={styles.seg} accessibilityRole="radiogroup">
          {(['Yes', 'No'] as const).map(v => (
            <Pressable
              key={v}
              onPress={() => onChange(v)}
              style={[styles.segPart, text === v && (v === 'Yes' ? styles.segYes : styles.segNo)]}
              accessibilityRole="radio"
              accessibilityState={{ checked: text === v }}
              testID={`${testID}-${v}`}>
              <Text style={[styles.segText, text === v && styles.segTextOn]}>{v === 'Yes' ? t('card.yes') : t('card.no')}</Text>
            </Pressable>
          ))}
        </View>
      ) : field.type === 'choice' || field.type === 'multichoice' ? (
        <View>
          {field.type === 'multichoice' ? <Text style={styles.hint}>{t('card.chooseAll')}</Text> : null}
          <View style={styles.pills}>
            {field.options.map(o => {
              const on = field.type === 'choice' ? text === o : picked.includes(o);
              return (
                <Pressable
                  key={o}
                  onPress={() => onChange(field.type === 'choice' ? o : on ? picked.filter(x => x !== o) : [...picked, o])}
                  style={[styles.pill, on && styles.pillOn]}
                  accessibilityRole={field.type === 'choice' ? 'radio' : 'checkbox'}
                  accessibilityState={{ checked: on }}
                  testID={`${testID}-${o}`}>
                  <View style={[styles.mark, field.type === 'choice' ? styles.dot : styles.box, on && (field.type === 'choice' ? styles.dotOn : styles.boxOn)]} />
                  <Text style={[styles.pillText, on && styles.pillTextOn]}>{o}</Text>
                </Pressable>
              );
            })}
          </View>
        </View>
      ) : (
        <View>
          <OutlinedInput value={text} onChangeText={onChange} multiline maxLength={1000} placeholder={t('card.commentPlaceholder')} testID={`${testID}-text`} />
          <Text style={styles.count}>{`${text.length} / 1000`}</Text>
        </View>
      )}
    </View>
  );
}

// ------------------------------------------------------------------------------------------- a given feedback

function GivenDetail({ g, t, onClose }: { g: GivenFeedback; t: FeedbackT; onClose: () => void }) {
  const label = (a: GivenAnswer) => a.label || (a.key === 'reasons' ? t('card.reasons') : a.key === 'comment' ? t('card.comment') : t('given.overall'));
  const form = stageForm(t, g);
  return (
    <View style={styles.fill} testID={`feedback-given-${g.id}-detail`}>
      <ScrollView contentContainerStyle={styles.page}>
        <ModuleChip t={t} module={g.module} />
        <Text style={styles.title}>{stageTitle(t, g)}</Text>
        {form ? <Text style={styles.meta}>{form}</Text> : null}
        <View style={styles.facts}>
          {[
            [t('given.askedOn'), dayOf(g.askedOn)],
            [t('given.givenOn'), g.givenOn],
            [t('given.channel'), channelText(t, g.channel)],
          ].map(([k, v]) => (
            <View key={k} style={styles.fact}>
              <Text style={styles.factKey}>{k}</Text>
              <Text style={styles.factValue}>{v}</Text>
            </View>
          ))}
        </View>
        {g.answers.map((a, i) => {
          const values = a.values?.length ? a.values : a.value ? [a.value] : [];
          const n = Number(a.value);
          return (
            <View key={a.key} style={styles.qa} testID={`feedback-given-${g.id}-${a.key}`}>
              <View style={styles.qRow}>
                <Num n={i + 1} />
                <Text style={styles.questionText}>{label(a)}</Text>
              </View>
              <View style={styles.answer}>
                {a.type === 'rating' && n >= 1 && n <= 5 ? (
                  <Text>
                    <Stars n={n} />
                    <Text style={styles.starWords}>{'  ' + starWords(t, n)}</Text>
                  </Text>
                ) : a.type === 'comment' && a.value ? (
                  <Text style={styles.quote}>{a.value}</Text>
                ) : a.type !== 'rating' && a.type !== 'comment' && values.length ? (
                  values.map(v => (
                    <Text key={v} style={[styles.ans, a.type === 'yesno' && v === 'Yes' && styles.ansYes, a.type === 'yesno' && v === 'No' && styles.ansNo]}>
                      {a.type === 'yesno' ? (v === 'Yes' ? t('card.yes') : v === 'No' ? t('card.no') : v) : v}
                    </Text>
                  ))
                ) : (
                  <Text style={styles.none}>{t('given.notAnswered')}</Text>
                )}
              </View>
            </View>
          );
        })}
      </ScrollView>
      <View style={[styles.footer, styles.footerNote]}>
        <Text style={styles.readOnly}>{t('given.readOnly')}</Text>
        <ZedButton title={t('given.close')} onPress={onClose} allCaps={false} style={styles.footButton} testID="feedback-given-close" />
      </View>
    </View>
  );
}

// ------------------------------------------------------------------------------------------------ the screen

export function FeedbackScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const t = useFeedbackTexts();
  const [tab, setTab] = useState<'give' | 'given'>('give');
  const [items, setItems] = useState<FeedbackItem[]>([]);
  const [given, setGiven] = useState<GivenFeedback[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [thanks, setThanks] = useState(false);
  const [answering, setAnswering] = useState<FeedbackItem | null>(null);
  const [viewing, setViewing] = useState<GivenFeedback | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const r = await app.api.getFeedback(app.loginId ?? '');
      if (!isSuccess(r)) setLoadError(r?.errorMessage?.trim() || t('error.load'));
      else {
        setItems(r.waiting ?? r.pending ?? []);
        setGiven(r.given ?? []);
      }
    } catch (e) {
      setLoadError(isAppTokenRefused(e) ? plainText(app, SIGN_IN_AGAIN) : t('error.load'));
    } finally {
      setLoading(false);
    }
  }, [app, t]);

  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  const close = () => {
    if (answering || viewing) {
      setAnswering(null);
      setViewing(null);
      return true;
    }
    return false;
  };
  useBackHandler(close);

  const act = async (item: FeedbackItem, call: () => Promise<BaseServiceResponse>, answered: boolean) => {
    setBusy(true);
    setError(null);
    try {
      const r = await call();
      if (!isSuccess(r)) return setError(r?.errorMessage?.trim() || t('error.failed'));
      setAnswering(null);
      if (answered) {
        setItems(list => list.filter(x => x.id !== item.id));
        setThanks(true);
        setTab('given');
        await load();
      } else setItems(list => list.map(x => (x.id === item.id ? { ...x, status: 'Skipped' } : x)));
    } catch (e) {
      setError(failure(t, app, e));
    } finally {
      setBusy(false);
    }
  };

  const open = (item: FeedbackItem) => {
    setError(null);
    setThanks(false);
    setAnswering(item);
  };

  const frame = (child: React.ReactNode) => (
    <ScreenFrame title={t('answer.title')} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => close() || nav.pop() }} testID="feedback">
      {child}
    </ScreenFrame>
  );

  if (answering)
    return frame(
      <FeedbackForm
        key={answering.id}
        item={answering}
        t={t}
        busy={busy}
        error={error}
        onSend={answers => act(answering, () => app.api.submitFeedback(app.loginId ?? '', answering.id, answers), true)}
        onSkip={() => act(answering, () => app.api.skipFeedback(app.loginId ?? '', answering.id), false)}
      />,
    );
  if (viewing) return frame(<GivenDetail g={viewing} t={t} onClose={() => setViewing(null)} />);

  return frame(
    <View style={styles.fill}>
      <View style={styles.tabs}>
        {(['give', 'given'] as const).map(k => (
          <Pressable key={k} onPress={() => setTab(k)} style={[styles.tab, tab === k && styles.tabOn]} accessibilityRole="tab" accessibilityState={{ selected: tab === k }} testID={`feedback-tab-${k}`}>
            <Text style={[styles.tabText, tab === k && styles.tabTextOn]}>{k === 'give' ? t('tab.give') : t('tab.given')}</Text>
            <Text style={[styles.badge, k === 'give' ? styles.badgeTodo : styles.badgeDone]}>{k === 'give' ? items.length : given.length}</Text>
          </Pressable>
        ))}
      </View>
      <ScrollView contentContainerStyle={styles.page}>
        {loadError ? (
          <Pressable onPress={load} testID="feedback-retry">
            <Text style={styles.error}>{loadError}</Text>
          </Pressable>
        ) : null}
        {tab === 'give' ? (
          <>
            <Text style={styles.intro}>{t('answer.intro')}</Text>
            {items.map(item => (
              <Pressable key={item.id} onPress={() => open(item)} style={styles.row} testID={`feedback-${item.id}-open`}>
                <ModuleChip t={t} module={moduleOf(item)} />
                <Text style={styles.rowTitle}>{stageTitle(t, item)}</Text>
                <Text style={styles.meta}>{[stageForm(t, item), t('list.asked', { Date: dayOf(item.createdOn) })].filter(Boolean).join('  ·  ')}</Text>
                <View style={styles.rowFoot}>
                  {item.status === 'Skipped' ? (
                    <Text style={styles.skipped} testID={`feedback-${item.id}-skipped`}>
                      {t('list.skipped')}
                    </Text>
                  ) : (
                    <View />
                  )}
                  <Text style={styles.give}>{t('list.give')}</Text>
                </View>
              </Pressable>
            ))}
            {!loading && !loadError && items.length === 0 ? <Text style={styles.empty}>{t('answer.none')}</Text> : null}
          </>
        ) : (
          <>
            {thanks ? (
              <Text style={styles.success} testID="feedback-thanks">
                {t('answer.thanks')}
              </Text>
            ) : null}
            <Text style={styles.intro}>{t('given.intro')}</Text>
            {given.map(g => (
              <Pressable key={g.id} onPress={() => setViewing(g)} style={styles.row} testID={`feedback-given-${g.id}`}>
                <ModuleChip t={t} module={g.module} />
                <Text style={styles.rowTitle}>{stageTitle(t, g)}</Text>
                <Text style={styles.meta}>{[t('given.on', { Date: dayOf(g.givenOn) }), channelText(t, g.channel)].join('  ·  ')}</Text>
                <View style={styles.rowFoot}>
                  {g.stars ? <Stars n={g.stars} /> : <View />}
                  <Text style={styles.give}>{t('given.view')}</Text>
                </View>
              </Pressable>
            ))}
            {!loading && !loadError && given.length === 0 ? <Text style={styles.empty}>{t('given.none')}</Text> : null}
          </>
        )}
        {loading ? <ActivityIndicator color={colors.appColor} style={{ margin: dimens.padding4 }} /> : null}
      </ScrollView>
    </View>,
  );
}

const INK = '#17373B';
const MUTED = '#5F6F70';
const TEAL = '#2E7D83';

const styles = StyleSheet.create({
  fill: { flex: 1, backgroundColor: colors.white },
  page: { padding: dimens.padding3, backgroundColor: colors.white, flexGrow: 1 },
  intro: { color: MUTED, fontSize: 13, marginBottom: dimens.padding3 },
  homeCard: { borderRadius: 8, padding: dimens.padding3, marginVertical: dimens.padding2, minHeight: 84, justifyContent: 'flex-end', overflow: 'hidden' },
  homeTitle: { color: colors.white, fontSize: 18, fontWeight: 'bold' },
  homeText: { color: colors.white, fontSize: 14, marginTop: 4 },
  tabs: { flexDirection: 'row', margin: dimens.padding3, marginBottom: 0, borderRadius: 10, backgroundColor: '#EEF3F3', padding: 3 },
  tab: { flex: 1, flexDirection: 'row', justifyContent: 'center', alignItems: 'center', paddingVertical: 9, borderRadius: 8 },
  tabOn: { backgroundColor: colors.white, elevation: 1 },
  tabText: { color: MUTED, fontSize: 14, fontWeight: 'bold' },
  tabTextOn: { color: INK },
  badge: { marginLeft: 6, paddingHorizontal: 7, borderRadius: 9, fontSize: 12, fontWeight: 'bold', overflow: 'hidden' },
  badgeTodo: { backgroundColor: '#FDECC8', color: '#7A4B00' },
  badgeDone: { backgroundColor: '#D7EFE0', color: '#1D6B35' },
  row: { borderWidth: 1, borderColor: '#DDE7E8', borderRadius: 12, padding: dimens.padding3, marginBottom: dimens.padding3, backgroundColor: colors.white },
  rowTitle: { color: INK, fontSize: 15, fontWeight: 'bold', marginTop: 6 },
  rowFoot: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginTop: dimens.padding2 },
  give: { color: TEAL, fontWeight: 'bold', fontSize: 14 },
  skipped: { backgroundColor: '#ECEFF1', color: '#4A5560', fontSize: 12, fontWeight: 'bold', paddingHorizontal: 8, paddingVertical: 2, borderRadius: 9, overflow: 'hidden' },
  chip: { alignSelf: 'flex-start', paddingHorizontal: 9, paddingVertical: 2, borderRadius: 9, fontSize: 12, fontWeight: 'bold', overflow: 'hidden' },
  title: { color: INK, fontSize: 18, fontWeight: 'bold', marginTop: 6 },
  meta: { color: MUTED, fontSize: 13, marginTop: 2 },
  progress: { marginTop: dimens.padding3 },
  bar: { height: 8, borderRadius: 4, backgroundColor: '#E6EDED', overflow: 'hidden' },
  barFill: { height: 8, backgroundColor: TEAL },
  progressText: { color: '#33474A', fontSize: 12, fontWeight: 'bold', marginTop: 4 },
  question: { marginTop: dimens.padding4 },
  qRow: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: dimens.padding2 },
  num: { width: 22, height: 22, borderRadius: 6, marginRight: 8, backgroundColor: '#E3F0EF', color: '#1E5F63', fontSize: 12, fontWeight: 'bold', textAlign: 'center', lineHeight: 22, overflow: 'hidden' },
  questionText: { flex: 1, color: INK, fontSize: 15, fontWeight: 'bold' },
  req: { color: '#B3261E' },
  optional: { color: MUTED, fontSize: 12, fontWeight: 'normal' },
  stars: { flexDirection: 'row', flexWrap: 'wrap' },
  starRow: { letterSpacing: 1 },
  starOn: { color: '#F2B33D' },
  starOff: { color: '#D5DFE0' },
  starBox: { padding: 5, marginRight: 6, marginBottom: 4, borderWidth: 1, borderColor: '#DBE5E6', borderRadius: 10 },
  starBoxOn: { borderColor: '#E2A93B', backgroundColor: '#FFF8E8' },
  starWords: { color: '#7A4B00', fontWeight: 'bold', fontSize: 14, marginTop: 2 },
  seg: { flexDirection: 'row', alignSelf: 'flex-start', borderWidth: 1, borderColor: '#C9D7D9', borderRadius: 10, overflow: 'hidden' },
  segPart: { paddingVertical: 9, paddingHorizontal: 28 },
  segYes: { backgroundColor: '#1D6B35' },
  segNo: { backgroundColor: '#9B2C22' },
  segText: { color: '#33474A', fontSize: 14, fontWeight: 'bold' },
  segTextOn: { color: colors.white },
  hint: { color: MUTED, fontSize: 12, marginBottom: 6 },
  pills: { flexDirection: 'row', flexWrap: 'wrap' },
  pill: { flexDirection: 'row', alignItems: 'center', paddingVertical: 7, paddingHorizontal: 12, marginRight: 8, marginBottom: 8, borderWidth: 1, borderColor: '#C9D7D9', borderRadius: 18 },
  pillOn: { backgroundColor: '#E3F0EF', borderColor: TEAL },
  pillText: { color: '#33474A', fontSize: 13, flexShrink: 1 },
  pillTextOn: { color: INK, fontWeight: 'bold' },
  mark: { width: 14, height: 14, marginRight: 7, borderWidth: 2, borderColor: '#9FB3B5' },
  dot: { borderRadius: 7 },
  box: { borderRadius: 3 },
  dotOn: { borderWidth: 4, borderColor: TEAL },
  boxOn: { backgroundColor: TEAL, borderColor: TEAL },
  count: { color: MUTED, fontSize: 12, textAlign: 'right', marginTop: 4 },
  footer: { flexDirection: 'row', justifyContent: 'flex-end', alignItems: 'center', flexWrap: 'wrap', padding: dimens.padding3, borderTopWidth: 1, borderTopColor: '#E6EDED', backgroundColor: colors.white },
  footerNote: { justifyContent: 'space-between' },
  footButton: { marginLeft: dimens.padding2, minWidth: 120 },
  readOnly: { flex: 1, color: MUTED, fontSize: 12, marginRight: dimens.padding2 },
  facts: { flexDirection: 'row', flexWrap: 'wrap', marginTop: dimens.padding3, marginHorizontal: -4 },
  fact: { flexGrow: 1, flexBasis: '30%', margin: 4, padding: 8, borderRadius: 10, borderWidth: 1, borderColor: '#E3EAEB', backgroundColor: '#F5F8F8' },
  factKey: { color: MUTED, fontSize: 11, fontWeight: 'bold' },
  factValue: { color: INK, fontSize: 13, fontWeight: 'bold', marginTop: 2 },
  qa: { borderWidth: 1, borderColor: '#E3EAEB', borderRadius: 12, padding: dimens.padding3, marginTop: dimens.padding3 },
  answer: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', marginLeft: 30 },
  ans: { paddingHorizontal: 10, paddingVertical: 3, marginRight: 6, marginBottom: 4, borderRadius: 12, backgroundColor: '#E3F0EF', color: '#1E5F63', fontSize: 13, fontWeight: 'bold', overflow: 'hidden' },
  ansYes: { backgroundColor: '#D7EFE0', color: '#1D6B35' },
  ansNo: { backgroundColor: '#FBDCD9', color: '#9B2C22' },
  quote: { flex: 1, padding: 10, borderRadius: 10, borderWidth: 1, borderColor: '#E3EAEB', backgroundColor: '#F7F9F9', color: INK, fontSize: 14, lineHeight: 20 },
  none: { color: '#6B7A7D', fontStyle: 'italic', fontSize: 13 },
  error: { color: colors.ncRed, marginTop: dimens.padding2, fontSize: 14 },
  success: { color: '#1D6B35', fontWeight: 'bold', marginBottom: dimens.padding3, fontSize: 14 },
  empty: { textAlign: 'center', color: colors.labelColor, marginTop: 32, fontSize: 14 },
});
