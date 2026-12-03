/**
 * New (2026-12-03, the product owner approved the Feedback module): the unit's feedback in the app.
 *  - FeedbackHomeCard: the Dashboard's "Your feedback" card while steps wait for an answer (assessment completed, certificate
 *    issued, handholding milestone, surveillance, incentive paid); it opens the answer screen.
 *  - FeedbackScreen: one card per step: the Admin's question, 1 to 5 stars, the reason ticks, an optional comment; Submit or
 *    "Not now" (the card can still be answered on the web or from the mail's link).
 *  - MyFeedbackScreen: the unit's feedback, suggestions and complaints with their ticket number, status and the ZED team's
 *    replies, and the form for a new one (type, sub-category, subject, message, an optional photo or PDF of less than 5 MB).
 * The same items and tickets as the web (MSME dashboard, My feedback). Every wording is an Admin text (app.msme.feedback.*).
 */
import React, { useCallback, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  CheckBox,
  colors,
  dimens,
  FieldLabel,
  GradientFill,
  Icon,
  isAppTokenRefused,
  isNetworkError,
  isSuccess,
  OutlinedButton,
  OutlinedInput,
  RadioButton,
  removePhoto,
  ScreenFrame,
  useFocusEffect,
  useNavigation,
  useUi,
  ZedButton,
  type BaseServiceResponse,
  type IconDefinition,
  type PhotoData,
  type PhotoSource,
} from '@zed/shared';
import { useOpenDrawer } from '../app/AppDrawer';
import { useMsme } from '../app/context';
import { useScreenCapture } from '../components/capture';
import { plainText } from '../components/documents';
import {
  aboutText,
  categoryName,
  FEEDBACK_CATEGORIES,
  starWords,
  stepName,
  ticketProblem,
  ticketStatusName,
  useFeedbackTexts,
  type FeedbackCategory,
  type FeedbackItem,
  type FeedbackT,
  type FeedbackTicket,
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
  onSend: (stars: number, reasons: string[], comment: string) => void;
  onSkip: () => void;
}) {
  const [stars, setStars] = useState(0);
  const [picked, setPicked] = useState<string[]>([]);
  const [comment, setComment] = useState('');
  const [note, setNote] = useState<string | null>(null);
  const about = aboutText(t, item);
  const id = `feedback-${item.id}`;

  const send = () => {
    if (!stars) return setNote(t('card.pickStars'));
    setNote(null);
    onSend(stars, picked, comment.trim());
  };

  return (
    <View style={styles.card} testID={id}>
      <Text style={styles.step}>{stepName(t, item.step).toUpperCase()}</Text>
      {about ? <Text style={styles.about}>{about}</Text> : null}
      <Text style={styles.question}>{item.question}</Text>
      <View style={styles.stars} accessibilityRole="radiogroup">
        {[1, 2, 3, 4, 5].map(n => (
          <Pressable
            key={n}
            onPress={() => setStars(n)}
            hitSlop={4}
            accessibilityRole="radio"
            accessibilityState={{ checked: stars === n }}
            accessibilityLabel={t('card.starLabel', { Count: n })}
            testID={`${id}-star-${n}`}>
            <Icon icon={n <= stars ? STAR_ON : STAR} />
          </Pressable>
        ))}
        {stars ? <Text style={styles.starWords}>{starWords(t, stars)}</Text> : null}
      </View>
      {item.reasons.length ? (
        <View>
          <FieldLabel label={t('card.reasons')} />
          {item.reasons.map(r => (
            <CheckBox
              key={r}
              label={r}
              checked={picked.includes(r)}
              onChange={c => setPicked(p => (c ? [...p, r] : p.filter(x => x !== r)))}
              testID={`${id}-reason-${r}`}
            />
          ))}
        </View>
      ) : null}
      <FieldLabel label={t('card.comment')} />
      <OutlinedInput value={comment} onChangeText={setComment} multiline maxLength={1000} testID={`${id}-comment`} />
      {note || error ? <Text style={styles.error}>{note || error}</Text> : null}
      <View style={styles.actions}>
        <OutlinedButton title={t('card.skip')} onPress={() => !busy && onSkip()} style={styles.actionButton} testID={`${id}-skip`} />
        <ZedButton title={t('card.submit')} onPress={send} disabled={busy} allCaps={false} style={styles.actionButton} testID={`${id}-submit`} />
      </View>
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
            onSend={(stars, reasons, comment) => act(item, () => app.api.submitFeedback(app.loginId ?? '', item.id, stars, reasons, comment), true)}
            onSkip={() => act(item, () => app.api.skipFeedback(app.loginId ?? '', item.id), false)}
          />
        ))}
        {!loading && !loadError && items.length === 0 ? <Text style={styles.empty}>{t('answer.none')}</Text> : null}
        {loading ? <ActivityIndicator color={colors.appColor} style={{ margin: dimens.padding4 }} /> : null}
        <Pressable onPress={() => nav.push('MyFeedback')} style={styles.link} testID="feedback-my">
          <Text style={styles.linkText}>{t('answer.myLink')}</Text>
        </Pressable>
      </ScrollView>
    </ScreenFrame>
  );
}

// ------------------------------------------------------------------------------------------------- My Feedback

export function MyFeedbackScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const t = useFeedbackTexts();
  const openDrawer = useOpenDrawer('feedback');
  const [tickets, setTickets] = useState<FeedbackTicket[]>([]);
  const [options, setOptions] = useState<FeedbackCategory[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [form, setForm] = useState(false);
  const [category, setCategory] = useState<string>('Feedback');
  const [subId, setSubId] = useState<number | null>(null);
  const [subject, setSubject] = useState('');
  const [message, setMessage] = useState('');
  const [photo, setPhoto] = useState<PhotoData | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [created, setCreated] = useState<string | null>(null);
  const capturer = useScreenCapture('snackbar', undefined, 5);
  const subOptions = options.filter(o => o.category === category);

  const load = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const r = await app.api.getFeedback(app.loginId ?? '');
      if (!isSuccess(r)) setLoadError(r?.errorMessage?.trim() || t('error.load'));
      else {
        setTickets(r.tickets ?? []);
        setOptions(r.categories ?? []);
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

  const dropPhoto = async () => {
    if (photo) await removePhoto(app.photos, photo).catch(() => undefined);
    setPhoto(null);
  };

  const attach = async () => {
    const choices = [t('form.takePhoto'), t('form.pickPhoto'), t('form.pickPdf'), t('form.cancelPick')];
    const i = await ui.pickItem(t('form.sheetTitle'), choices, { icons: ['camera', 'gallery', 'pdf', null], cancelIndex: 3 });
    const source: PhotoSource | null = i === 0 ? 'camera' : i === 1 ? 'gallery' : i === 2 ? 'pdf' : null;
    if (!source) return;
    const picked = await capturer.capture(source);
    if (!picked) return;
    await dropPhoto();
    setPhoto(picked);
  };

  const cancel = async () => {
    await dropPhoto();
    setForm(false);
    setFormError(null);
  };

  const send = async () => {
    const problem = ticketProblem(t, { subCategories: subOptions.length, subId, subject, message });
    if (problem) return setFormError(problem);
    setFormError(null);
    ui.showLoading();
    try {
      const r = await app.api.submitFeedbackTicket(app.loginId ?? '', { category, categoryId: subId, subject: subject.trim(), message: message.trim() }, photo);
      if (!isSuccess(r)) return setFormError(r?.errorMessage?.trim() || t('error.failed'));
      setCreated(t('form.created', { TicketNo: r.ticketNo ?? '' }));
      await dropPhoto();
      setForm(false);
      setSubject('');
      setMessage('');
      setSubId(null);
      await load();
    } catch (e) {
      setFormError(failure(t, app, e));
    } finally {
      ui.hideLoading();
    }
  };

  return (
    <ScreenFrame title={t('my.title')} onMenu={openDrawer} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="my-feedback">
      <ScrollView contentContainerStyle={styles.page} keyboardShouldPersistTaps="handled">
        <Text style={styles.intro}>{t('my.intro')}</Text>
        {created ? (
          <Text style={styles.success} testID="ticket-created">
            {created}
          </Text>
        ) : null}
        {form ? (
          <View style={styles.card} testID="ticket-form">
            <Text style={styles.formTitle}>{t('form.title')}</Text>
            <FieldLabel label={t('form.category')} />
            <View style={styles.choices}>
              {FEEDBACK_CATEGORIES.map(c => (
                <RadioButton
                  key={c}
                  label={categoryName(t, c)}
                  selected={category === c}
                  onPress={() => {
                    setCategory(c);
                    setSubId(null);
                  }}
                  style={styles.choice}
                  testID={`ticket-category-${c}`}
                />
              ))}
            </View>
            {subOptions.length ? (
              <>
                <FieldLabel label={t('form.subCategory')} />
                <View style={styles.choices}>
                  {subOptions.map(o => (
                    <RadioButton key={o.id} label={o.name} selected={subId === o.id} onPress={() => setSubId(o.id)} style={styles.choice} testID={`ticket-sub-${o.id}`} />
                  ))}
                </View>
              </>
            ) : null}
            <FieldLabel label={t('form.subject')} />
            <OutlinedInput value={subject} onChangeText={setSubject} maxLength={200} testID="ticket-subject" />
            <FieldLabel label={t('form.message')} />
            <OutlinedInput value={message} onChangeText={setMessage} multiline maxLength={4000} testID="ticket-message" />
            {photo ? (
              <View style={styles.fileRow}>
                <Text style={styles.fileText}>{t('form.attached')}</Text>
                <Pressable onPress={dropPhoto} hitSlop={8} testID="ticket-remove-file">
                  <Text style={styles.linkText}>{t('form.removeFile')}</Text>
                </Pressable>
              </View>
            ) : (
              <Pressable onPress={attach} style={styles.link} testID="ticket-attach">
                <Text style={styles.linkText}>{t('form.attach')}</Text>
              </Pressable>
            )}
            {formError ? <Text style={styles.error}>{formError}</Text> : null}
            <View style={styles.actions}>
              <OutlinedButton title={t('form.cancel')} onPress={cancel} style={styles.actionButton} testID="ticket-cancel" />
              <ZedButton title={t('form.send')} onPress={send} allCaps={false} style={styles.actionButton} testID="ticket-send" />
            </View>
          </View>
        ) : (
          <ZedButton
            title={t('my.newButton')}
            allCaps={false}
            onPress={() => {
              setCreated(null);
              setForm(true);
            }}
            style={{ marginBottom: dimens.padding3 }}
            testID="ticket-new"
          />
        )}
        {loadError ? (
          <Pressable onPress={load} testID="my-feedback-retry">
            <Text style={styles.error}>{loadError}</Text>
          </Pressable>
        ) : null}
        {tickets.map(k => (
          <View key={k.id} style={styles.ticket} testID="ticket">
            <View style={styles.ticketHead}>
              <Text style={styles.ticketNo}>{k.ticketNo}</Text>
              <Text style={[styles.badge, k.status === 'Resolved' ? styles.badgeDone : styles.badgeOpen]}>{ticketStatusName(t, k.status)}</Text>
            </View>
            <Text style={styles.meta}>{k.subCategory ? `${categoryName(t, k.category)} · ${k.subCategory}` : categoryName(t, k.category)}</Text>
            <Text style={styles.subject}>{k.subject}</Text>
            <Text style={styles.message}>{k.message}</Text>
            <Text style={styles.meta}>
              {t('my.sentOn', { Date: k.openedOn })}
              {k.hasAttachment ? ` · ${t('my.attachment')}` : ''}
            </Text>
            {k.replies.map((r, i) => (
              <View key={i} style={styles.reply}>
                <Text style={styles.replyHead}>{t('my.reply', { Date: r.repliedOn })}</Text>
                <Text style={styles.message}>{r.reply}</Text>
              </View>
            ))}
          </View>
        ))}
        {!loading && !loadError && tickets.length === 0 ? <Text style={styles.empty}>{t('my.empty')}</Text> : null}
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
  question: { color: '#17373B', fontSize: 16, fontWeight: 'bold', marginTop: dimens.padding2, marginBottom: dimens.padding2 },
  stars: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', marginBottom: dimens.padding2 },
  starWords: { marginLeft: dimens.padding2, color: colors.darkGrey2, fontWeight: 'bold', fontSize: 14 },
  actions: { flexDirection: 'row', justifyContent: 'flex-end', flexWrap: 'wrap', marginTop: dimens.padding3 },
  actionButton: { marginLeft: dimens.padding2, marginTop: dimens.padding1, minWidth: 120 },
  error: { color: colors.ncRed, marginTop: dimens.padding2, fontSize: 14 },
  success: { color: '#1D6B35', fontWeight: 'bold', marginBottom: dimens.padding3, fontSize: 14 },
  empty: { textAlign: 'center', color: colors.labelColor, marginTop: 32, fontSize: 14 },
  link: { paddingVertical: dimens.padding2 },
  linkText: { color: colors.appColorDark, fontWeight: 'bold', fontSize: 14 },
  formTitle: { fontSize: 16, fontWeight: 'bold', color: '#17373B', marginBottom: dimens.padding2 },
  choices: { flexDirection: 'row', flexWrap: 'wrap', marginBottom: dimens.padding1 },
  choice: { marginRight: dimens.padding3, marginBottom: dimens.padding1 },
  fileRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', paddingVertical: dimens.padding2 },
  fileText: { color: colors.darkGrey, fontSize: 14 },
  ticket: { borderWidth: 1, borderColor: '#DDE7E8', borderRadius: 10, padding: dimens.padding3, marginBottom: dimens.padding2 },
  ticketHead: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap' },
  ticketNo: { fontWeight: 'bold', color: '#1F5C61', fontSize: 15 },
  badge: { fontSize: 12, fontWeight: 'bold', paddingHorizontal: 10, paddingVertical: 3, borderRadius: 12, overflow: 'hidden' },
  badgeOpen: { backgroundColor: '#FFF3D6', color: '#8A5A00' },
  badgeDone: { backgroundColor: '#E3F4E8', color: '#1D6B35' },
  meta: { color: colors.darkGrey2, fontSize: 13, marginTop: 4 },
  subject: { fontSize: 15, fontWeight: 'bold', color: colors.black, marginTop: dimens.padding2 },
  message: { fontSize: 14, color: colors.darkGrey, marginTop: 4 },
  reply: { marginTop: dimens.padding2, padding: dimens.padding2, backgroundColor: '#F1F8F8', borderLeftWidth: 3, borderLeftColor: '#2F7C83', borderRadius: 6 },
  replyHead: { fontSize: 12, fontWeight: 'bold', color: '#1F5C61' },
});
