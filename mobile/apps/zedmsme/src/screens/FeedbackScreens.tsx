/**
 * New (2026-12-03, the product owner approved the Feedback module): the unit's feedback in the app.
 *  - FeedbackHomeCard: the Dashboard's "Your feedback" card while steps wait for an answer (assessment completed, certificate
 *    issued, handholding milestone, surveillance, incentive paid); it opens the answer screen.
 *  - FeedbackScreen: one card per step; Submit or "Not now" (the card can still be answered on the web or from the mail's link).
 *    2026-12-09 (the user: "create a section for feedback form where we can customize the fields"): the card is the step's form
 *    of the Admin, question by question: 1 to 5 stars, Yes / No, one choice, several choices or a comment, required or optional.
 *    No tickets (the user: "It is not an ticketing system"): the My Feedback screen is gone; the menu item opens this screen.
 * The same cards as the web (MSME dashboard). Every wording is an Admin text (app.msme.feedback.*).
 */
import React, { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  CheckBox,
  colors,
  dimens,
  GradientFill,
  Icon,
  isAppTokenRefused,
  isNetworkError,
  isSuccess,
  OutlinedButton,
  OutlinedInput,
  RadioButton,
  ScreenFrame,
  useFocusEffect,
  useNavigation,
  ZedButton,
  type BaseServiceResponse,
  type IconDefinition,
} from '@zed/shared';
import { useMsme } from '../app/context';
import { plainText } from '../components/documents';
import {
  aboutText,
  answersProblem,
  cleanAnswers,
  formOf,
  starWords,
  stepName,
  useFeedbackTexts,
  type FeedbackAnswers,
  type FeedbackField,
  type FeedbackItem,
  type FeedbackT,
} from '../feedback';

const SIGN_IN_AGAIN = 'app.msme.documents.signInAgain';

const STAR: IconDefinition = {
  width: 34,
  height: 34,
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

// ---------------------------------------------------------------------------------------------------- one card

function FeedbackCard({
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
  const about = aboutText(t, item);
  const id = `feedback-${item.id}`;
  const set = (key: string, v: number | string | string[]) => setAnswers(a => ({ ...a, [key]: v }));

  const send = () => {
    const problem = answersProblem(t, fields, answers);
    if (problem) return setNote(problem);
    setNote(null);
    onSend(cleanAnswers(answers));
  };

  return (
    <View style={styles.card} testID={id}>
      <Text style={styles.step}>{stepName(t, item.step, item.name).toUpperCase()}</Text>
      {about ? <Text style={styles.about}>{about}</Text> : null}
      {fields.map(f => (
        <FeedbackQuestion key={f.key} field={f} value={answers[f.key]} t={t} testID={`${id}-${f.key}`} onChange={v => set(f.key, v)} />
      ))}
      {note || error ? <Text style={styles.error}>{note || error}</Text> : null}
      <View style={styles.actions}>
        <OutlinedButton title={t('card.skip')} onPress={() => !busy && onSkip()} style={styles.actionButton} testID={`${id}-skip`} />
        <ZedButton title={t('card.submit')} onPress={send} disabled={busy} allCaps={false} style={styles.actionButton} testID={`${id}-submit`} />
      </View>
    </View>
  );
}

/** One question of a card, by its type. */
function FeedbackQuestion({
  field,
  value,
  t,
  testID,
  onChange,
}: {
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
      <Text style={styles.questionText}>
        {field.label}
        {field.required ? '' : <Text style={styles.optional}>{'  ' + t('card.optional')}</Text>}
      </Text>
      {field.type === 'rating' ? (
        <View style={styles.stars} accessibilityRole="radiogroup">
          {[1, 2, 3, 4, 5].map(n => (
            <Pressable
              key={n}
              onPress={() => onChange(n)}
              hitSlop={4}
              accessibilityRole="radio"
              accessibilityState={{ checked: stars === n }}
              accessibilityLabel={t('card.starLabel', { Count: n })}
              testID={`${testID}-star-${n}`}>
              <Icon icon={n <= stars ? STAR_ON : STAR} />
            </Pressable>
          ))}
          {stars ? <Text style={styles.starWords}>{starWords(t, stars)}</Text> : null}
        </View>
      ) : field.type === 'yesno' || field.type === 'choice' ? (
        <View style={styles.choices}>
          {(field.type === 'yesno' ? [['Yes', t('card.yes')], ['No', t('card.no')]] : field.options.map(o => [o, o])).map(([v, label]) => (
            <RadioButton key={v} label={label!} selected={text === v} onPress={() => onChange(v!)} style={styles.choice} testID={`${testID}-${v}`} />
          ))}
        </View>
      ) : field.type === 'multichoice' ? (
        <View>
          {field.options.map(o => (
            <CheckBox
              key={o}
              label={o}
              checked={picked.includes(o)}
              onChange={c => onChange(c ? [...picked, o] : picked.filter(x => x !== o))}
              testID={`${testID}-${o}`}
            />
          ))}
        </View>
      ) : (
        <OutlinedInput value={text} onChangeText={onChange} multiline maxLength={1000} placeholder={t('card.commentPlaceholder')} testID={`${testID}-text`} />
      )}
    </View>
  );
}

// ------------------------------------------------------------------------------------------------ the answer screen

export function FeedbackScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const t = useFeedbackTexts();
  const [items, setItems] = useState<FeedbackItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [busy, setBusy] = useState<number | null>(null);
  const [errors, setErrors] = useState<Record<number, string>>({});
  const [thanks, setThanks] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const r = await app.api.getFeedback(app.loginId ?? '');
      if (!isSuccess(r)) setLoadError(r?.errorMessage?.trim() || t('error.load'));
      else setItems(r.pending ?? []);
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

  const act = async (item: FeedbackItem, call: () => Promise<BaseServiceResponse>, answered: boolean) => {
    setBusy(item.id);
    setErrors(e => ({ ...e, [item.id]: '' }));
    try {
      const r = await call();
      if (!isSuccess(r)) setErrors(e => ({ ...e, [item.id]: r?.errorMessage?.trim() || t('error.failed') }));
      else {
        setItems(list => list.filter(x => x.id !== item.id));
        if (answered) setThanks(true);
      }
    } catch (e) {
      setErrors(x => ({ ...x, [item.id]: failure(t, app, e) }));
    } finally {
      setBusy(null);
    }
  };

  return (
    <ScreenFrame title={t('answer.title')} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="feedback">
      <ScrollView contentContainerStyle={styles.page} keyboardShouldPersistTaps="handled">
        <Text style={styles.intro}>{t('answer.intro')}</Text>
        {thanks ? (
          <Text style={styles.success} testID="feedback-thanks">
            {t('answer.thanks')}
          </Text>
        ) : null}
        {loadError ? (
          <Pressable onPress={load} testID="feedback-retry">
            <Text style={styles.error}>{loadError}</Text>
          </Pressable>
        ) : null}
        {items.map(item => (
          <FeedbackCard
            key={item.id}
            item={item}
            t={t}
            busy={busy === item.id}
            error={errors[item.id] || null}
            onSend={answers => act(item, () => app.api.submitFeedback(app.loginId ?? '', item.id, answers), true)}
            onSkip={() => act(item, () => app.api.skipFeedback(app.loginId ?? '', item.id), false)}
          />
        ))}
        {!loading && !loadError && items.length === 0 ? <Text style={styles.empty}>{t('answer.none')}</Text> : null}
        {loading ? <ActivityIndicator color={colors.appColor} style={{ margin: dimens.padding4 }} /> : null}
      </ScrollView>
    </ScreenFrame>
  );
}

const styles = StyleSheet.create({
  page: { padding: dimens.padding3, backgroundColor: colors.white, flexGrow: 1 },
  intro: { color: colors.darkGrey2, fontSize: 14, marginBottom: dimens.padding3 },
  homeCard: { borderRadius: 8, padding: dimens.padding3, marginVertical: dimens.padding2, minHeight: 84, justifyContent: 'flex-end', overflow: 'hidden' },
  homeTitle: { color: colors.white, fontSize: 18, fontWeight: 'bold' },
  homeText: { color: colors.white, fontSize: 14, marginTop: 4 },
  card: { borderWidth: 1, borderColor: '#DDE7E8', borderRadius: 12, padding: dimens.padding3, marginBottom: dimens.padding3, backgroundColor: colors.white },
  step: { color: '#3F8F96', fontSize: 12, fontWeight: 'bold', letterSpacing: 0.4 },
  about: { color: colors.darkGrey2, fontSize: 13, marginTop: 2 },
  question: { marginTop: dimens.padding3 },
  questionText: { color: '#17373B', fontSize: 15, fontWeight: 'bold', marginBottom: dimens.padding2 },
  optional: { color: colors.darkGrey2, fontSize: 13, fontWeight: 'normal' },
  stars: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap' },
  starWords: { marginLeft: dimens.padding2, color: colors.darkGrey2, fontWeight: 'bold', fontSize: 14 },
  choices: { flexDirection: 'row', flexWrap: 'wrap' },
  choice: { marginRight: dimens.padding3, marginBottom: dimens.padding1 },
  actions: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', marginTop: dimens.padding3 },
  actionButton: { marginLeft: dimens.padding2, marginTop: dimens.padding1, minWidth: 120 },
  error: { color: colors.ncRed, marginTop: dimens.padding2, fontSize: 14 },
  success: { color: '#1D6B35', fontWeight: 'bold', marginBottom: dimens.padding3, fontSize: 14 },
  empty: { textAlign: 'center', color: colors.labelColor, marginTop: 32, fontSize: 14 },
});
