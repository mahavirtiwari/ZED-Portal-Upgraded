import React, { useCallback, useState } from 'react';
import { Image, Linking, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  colors,
  dimens,
  htmlToPlain,
  isSuccess,
  ScreenFrame,
  useAppText,
  useBackHandler,
  useFocusEffect,
  useNavigation,
  useRoute,
  useUi,
  ZedButton,
  ZedTextInput,
  CheckBox,
  isAppTokenRefused,
} from '@zed/shared';
import type { HandholdingLevel, MilestoneAction, MilestoneDecisionResponse, PaymentDetails, PaymentDetailsResponse, PaymentTokenRequest } from '../api';
import { useMsme } from '../app/context';
import { images } from '../assets/images';
import { plainText, withRenewedSignIn } from '../components/documents';
import { checkoutOrder, isPaid, startCheckout } from '../ccavenue';
import { coAnswerFields, coAnswerProblem, CoAssistQuestion, NO_CO_ANSWER, type CoAnswer } from '../components/CoAssistQuestion';
import type { CertificationType } from '../models';
import { Footer as LegacyFooter } from '../ui/legacy';
import { AMOUNT_ERROR, DetailsPage, FEE_ERROR, FeeError, PAYMENT_ERROR, TextPage } from './PaymentScreen';

/**
 * 2026-11-21 (the user: "Please add handholding payment screens also with the question"): Handholding Support in the ZED MSME
 * app, as the web page (msme/handholding, msme/payment/consultancy-payment) instead of opening the web. The levels open to the
 * unit with their milestones (ConsultancyPay/GetHandholdingStatus), and the payment of the milestone due: disclaimer,
 * instructions, GSTIN / TDS / joining reward, at milestone 1 "Did any Consultant Organisation assist you?" (CoAssistQuestion),
 * the summary, then the CCAvenue checkout (ConsultancyPay/GetToken) or, with nothing to pay, the confirmation
 * (ConsultancyPay/SubmitZeroPaymentDetails). The server checks everything again.
 */

const STATUS_ERROR = 'Handholding Support could not be loaded. Check your internet connection and try again.';
const MILESTONE_TITLES = [
  'Baseline Diagnostic Study and Handholding Action Plan',
  'Implementation & Progress Review 1',
  'Implementation & Progress Review 2',
];

export const milestoneTitle = (n: number) => MILESTONE_TITLES[n - 1] ?? '';

const yes = (v: unknown) => v === true || v === 1 || v === '1' || (typeof v === 'string' && v.toLowerCase() === 'true');

/** "ANDHRA PRADESH" as "Andhra Pradesh". */
const stateName = (v: string | null | undefined) =>
  (v ?? '').trim().toLowerCase().replace(/(^|\s)([a-z])/g, (m) => m.toUpperCase()).replace(/ And /g, ' and ') || 'State';

/** The web page's notes over the summary: a state subsidy row, "pay all at milestone 1" (milestone 1, or 2 and 3 already paid). */
export function handholdingNotes(fee: PaymentDetails | null | undefined, level: string): string[] {
  if (!fee) return [];
  const notes: string[] = [];
  const state = (fee.StateSubsidyLabel ?? '').trim();
  // The label is the share alone, "(100%)": the state's name goes before it, as on the web page.
  if (state) notes.push(state.startsWith('(') ? `${stateName(fee.StateName)} Govt. subsidy ${state}` : state);
  else if (yes(fee.PayAllAtMilestone1)) {
    const m = String(fee.MileStone ?? '');
    if (m === '1') notes.push(`This payment covers all three milestones of ${level} handholding. Milestones 2 and 3 will have nothing more to pay.`);
    else if (m === '2' || m === '3') notes.push(`Milestone ${m} was paid with milestone 1: there is nothing to pay. Proceed to start it.`);
  }
  return notes;
}

/** 2026-12-17: why a closed level is closed, as the web page words it (msme.handholding.levelCard.locked.*). */
export function lockReason(level: HandholdingLevel): string {
  const name = level.name;
  const certified = level.certifiedLevel ? levelName(level.certifiedLevel) : '';
  // 2026-12-29: closed because the certificate is suspended, withdrawn or expired: the server says so.
  if (level.lockReason) return level.lockReason;
  switch (level.lockCode) {
    case 'certified':
      return `Not needed: your unit is already ${certified || name} certified.`;
    case 'zedx':
      return 'Opens when your unit is ZED Gold certified.';
    case 'closed':
      return 'This level is not open for applications at present.';
    case 'busy':
      return `Opens when your ${level.lockWith ?? ''} handholding is complete.`;
    case 'taken':
      return level.lockOpensAt
        ? `Handholding is taken once at each certification level: ${level.lockWith ?? ''} handholding is taken at ${certified} level. ${name} handholding opens when your unit is ZED ${levelName(level.lockOpensAt)} certified.`
        : `Handholding is taken once at each certification level: ${level.lockWith ?? ''} handholding is taken at ${certified} level.`;
    default:
      return 'Opens when your unit is ZED Bronze certified.';
  }
}

const levelName = (level: string) => (level === 'ZEDX' ? 'ZED-X' : level);
const LOGOS: Record<string, number> = { Silver: images.silver, Gold: images.gold, ZEDX: images.zedx };
const STEP_NAMES = ['Baseline', 'Review 1', 'Review 2', 'Complete'];
const COST_NOTE = 'You pay at the start of each milestone; the next milestone opens after you accept the previous one. The cost, the subsidy and your contribution are shown before you pay.';

/** The phase of a level (an older server sends none: started or open = its milestones, else closed). */
export function phaseOf(level: HandholdingLevel): 'NotStarted' | 'InProgress' | 'Completed' | 'Locked' {
  if (level.phase) return level.phase;
  if (level.milestonesStarted > 0) return 'InProgress';
  return level.enabled === false ? 'Locked' : 'NotStarted';
}

/** A level the unit can open: one it can apply for now, or one it started (its milestones and reports). */
const opens = (level: HandholdingLevel) => phaseOf(level) !== 'Locked';

/**
 * The unit's handholding levels, as the web page (2026-12-17, the user: "There is no 3 cards visible as in web ... Please
 * implement the same"): the three level cards (ZED Silver, ZED Gold, ZED-X) always, a closed one with its reason; the chosen
 * level's milestones with Pay, View report, Accept and Reject; and the reports of the level's earlier rounds.
 */
export function HandholdingScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const zedId = app.user?.MsmeDetails?.ZedId ?? '';
  const [levels, setLevels] = useState<HandholdingLevel[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [chosen, setChosen] = useState<string | null>(null);

  const load = useCallback(async () => {
    ui.showLoading();
    setError(null);
    try {
      const r = await app.api.getHandholdingStatus(zedId);
      if (!isSuccess(r)) throw new Error(r.errorMessage?.trim() || STATUS_ERROR);
      setLevels(r.levels ?? []);
    } catch (e) {
      setLevels(null);
      setError(e instanceof Error && e.message.trim() ? e.message : STATUS_ERROR);
    } finally {
      ui.hideLoading();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [app, zedId]);

  // Again after a payment (back from the payment screen).
  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  // The chosen level, else as the web: one in progress, then one the unit can take now, then one it finished.
  const selected =
    levels?.find(l => l.certification === chosen && opens(l)) ??
    levels?.find(l => phaseOf(l) === 'InProgress') ??
    levels?.find(l => phaseOf(l) === 'NotStarted') ??
    levels?.find(l => phaseOf(l) === 'Completed') ??
    null;

  const openReport = async (level: HandholdingLevel, milestone: number, round?: number) => {
    ui.showLoading();
    try {
      const r = await withRenewedSignIn(app, () => app.api.getMilestoneReportLink(level.certification, milestone, round));
      if (String(r.status) === '1' && r.url) await Linking.openURL(r.url);
      else ui.showAlert(r.errorMessage?.trim() || 'The report is available once the milestone is complete.');
    } catch (e) {
      if (isAppTokenRefused(e)) ui.showAlert(plainText(app, 'app.msme.report.signInAgain'));
      else ui.toast(plainText(app, 'app.msme.report.openFailed'));
    } finally {
      ui.hideLoading();
    }
  };

  const pay = (l: HandholdingLevel) => nav.push('HandholdingPayment', { certification: l.certification, name: l.name, milestone: l.nextMilestone });

  return (
    <ScreenFrame title="Handholding Support" backBar={{ zedId, onBack: () => nav.pop() }} testID="handholding">
      {error != null ? (
        <View style={{ flex: 1 }} testID="handholding-error">
          <View style={styles.centre}>
            <Text style={styles.message}>{error}</Text>
          </View>
          <LegacyFooter onBack={() => nav.pop()} proceedTitle="RETRY" onProceed={() => void load()} backTestID="handholding-back" proceedTestID="handholding-retry" />
        </View>
      ) : levels == null ? null : levels.length === 0 ? (
        <View style={styles.centre} testID="handholding-none">
          <Text style={styles.message}>Handholding Support is not open for your unit yet. It opens for the next level once your unit is ZED certified.</Text>
        </View>
      ) : (
        <ScrollView contentContainerStyle={styles.page}>
          <Text style={styles.lead}>Consultancy to help your unit reach its next level. Handholding can be taken once at each certification level.</Text>
          {levels.map(l => (
            <LevelCard
              key={l.certification}
              level={l}
              selected={selected?.certification === l.certification}
              onSelect={() => setChosen(l.certification)}
              onApply={() => (l.canPay ? pay(l) : setChosen(l.certification))}
            />
          ))}
          {selected ? (
            <>
              <View style={styles.sectionRow}>
                <Text style={styles.section}>{`${selected.name} handholding: milestones`}</Text>
                <Pressable onPress={() => ui.showAlert(COST_NOTE)} hitSlop={8} testID="handholding-cost">
                  <Text style={styles.sectionLink}>Cost & subsidy ⓘ</Text>
                </Pressable>
              </View>
              <Milestones
                level={selected}
                onPay={() => pay(selected)}
                onReport={n => void openReport(selected, n)}
                onDecide={action =>
                  selected.awaitingAcceptance &&
                  nav.push('HandholdingMilestone', { certification: selected.certification, name: selected.name, milestone: selected.awaitingAcceptance, action })
                }
              />
              {(selected.earlierRounds ?? 0) > 0 ? (
                <>
                  <Text style={[styles.section, styles.sectionAlone]}>Earlier handholding</Text>
                  {Array.from({ length: Math.min(selected.earlierRounds ?? 0, 99) }, (_, i) => (selected.earlierRounds ?? 0) - i).map(round => (
                    <View key={round} style={styles.earlier} testID={`handholding-${selected.certification}-round${round}`}>
                      <Text style={styles.earlierTitle}>{`${selected.name} handholding, round ${round}`}</Text>
                      {[1, 2, 3].map(n => (
                        <View key={n} style={styles.reportRow}>
                          <Text style={styles.reportName}>{`Milestone ${n} · ${milestoneTitle(n)}`}</Text>
                          <Pressable onPress={() => void openReport(selected, n, round)} hitSlop={8} testID={`handholding-${selected.certification}-round${round}-m${n}`}>
                            <Text style={styles.reportLink}>View report</Text>
                          </Pressable>
                        </View>
                      ))}
                    </View>
                  ))}
                </>
              ) : null}
            </>
          ) : null}
        </ScrollView>
      )}
    </ScreenFrame>
  );
}

/** A level card: logo, name, state chip, Apply or Milestones, the four steps; a closed level with its reason instead. */
function LevelCard({ level, selected, onSelect, onApply }: { level: HandholdingLevel; selected: boolean; onSelect: () => void; onApply: () => void }) {
  const id = `handholding-${level.certification}`;
  const phase = phaseOf(level);
  const locked = phase === 'Locked';
  const notNeeded = locked && level.lockCode === 'certified';
  const chip = notNeeded
    ? { text: '🔒 NOT NEEDED', style: styles.chipLock }
    : locked
      ? { text: '🔒 LOCKED', style: styles.chipLock }
      : phase === 'Completed'
        ? { text: 'COMPLETED', style: styles.chipDone }
        : phase === 'InProgress'
          ? { text: 'IN PROGRESS', style: styles.chipProgress }
          : { text: 'NOT STARTED', style: styles.chipNew };
  // The step reached: milestones accepted so far (a milestone waiting or running is the current one).
  const done = phase === 'Completed' ? 4 : Math.max(0, level.milestonesStarted - 1);
  return (
    <Pressable
      onPress={locked ? undefined : onSelect}
      style={[styles.card, selected ? styles.cardSelected : null, locked && !notNeeded ? styles.cardLocked : null]}
      testID={id}
      accessibilityState={{ selected, disabled: locked }}
    >
      <View style={styles.top}>
        <Image source={LOGOS[level.certification] ?? images.silver} style={[styles.logo, locked ? styles.logoLocked : null]} />
        <View style={{ flex: 1 }}>
          <Text style={styles.for}>HANDHOLDING FOR</Text>
          <Text style={styles.name}>{level.certification === 'ZEDX' ? 'ZED-X (Export)' : `ZED ${level.name}`}</Text>
          <Text style={[styles.chip, chip.style]} testID={`${id}-chip`}>{chip.text}</Text>
        </View>
        {phase === 'NotStarted' ? (
          <ZedButton title="Apply →" onPress={onApply} style={styles.apply} testID={`${id}-apply`} />
        ) : !locked ? (
          <ZedButton title="Milestones" onPress={onSelect} style={[styles.apply, styles.ghost]} textStyle={styles.ghostText} testID={`${id}-open`} />
        ) : null}
      </View>
      {locked ? (
        <Text style={styles.lockNote} testID={`${id}-lock`}>{lockReason(level)}</Text>
      ) : (
        <View style={styles.steps}>
          <View style={styles.stepLine} />
          {STEP_NAMES.map((step, i) => {
            const on = i < done;
            const now = !on && i === done && phase === 'InProgress';
            return (
              <View key={step} style={styles.step}>
                <View style={[styles.stepDot, on ? styles.stepOn : now ? styles.stepNow : null]} />
                <Text style={[styles.stepText, on ? styles.stepTextOn : now ? styles.stepTextNow : null]}>{step}</Text>
              </View>
            );
          })}
        </View>
      )}
    </Pressable>
  );
}

/** The chosen level's milestones and completion, each with its state and actions. */
function Milestones({
  level,
  onPay,
  onReport,
  onDecide,
}: {
  level: HandholdingLevel;
  onPay: () => void;
  onReport: (milestone: number) => void;
  onDecide: (action: MilestoneAction) => void;
}) {
  const id = `handholding-${level.certification}`;
  const completed = phaseOf(level) === 'Completed';
  return (
    <View>
      {[1, 2, 3].map(n => {
        const started = level.milestonesStarted >= n;
        const waiting = level.awaitingAcceptance === n;
        const accepted = completed || level.milestonesStarted > n;
        const due = !started && n === level.nextMilestone && level.canPay;
        const state = waiting
          ? 'Waiting for your acceptance'
          : accepted
            ? 'Accepted'
            : started
              ? 'In progress'
              : due
                ? n === 1
                  ? 'Apply and pay to start'
                  : 'Due now'
                : `Starts after Milestone ${n - 1}`;
        const highlight = waiting || due;
        return (
          <View key={n} style={styles.ms} testID={`${id}-m${n}`}>
            <View style={[styles.num, accepted ? styles.numDone : highlight ? styles.numDue : null]}>
              <Text style={[styles.numText, accepted ? { color: colors.white } : highlight ? styles.dueText : null]}>{accepted ? '✓' : n}</Text>
            </View>
            <View style={[styles.mc, highlight ? styles.mcDue : null]}>
              <View style={styles.kRow}>
                <Text style={styles.k}>{`MILESTONE ${n}`}</Text>
                <Text style={[styles.kState, highlight ? styles.dueText : null]}>{n === 1 && !started && !due ? 'Not started' : state}</Text>
              </View>
              <Text style={styles.mt}>{milestoneTitle(n)}</Text>
              {due || waiting || accepted ? (
                <View style={styles.mb}>
                  {accepted || waiting ? (
                    <ZedButton title="View report" onPress={() => onReport(n)} style={[styles.small, styles.ghost]} textStyle={styles.ghostText} testID={`${id}-m${n}-report`} />
                  ) : null}
                  {waiting ? (
                    // 2026-12-16 (the user): Accept and Reject each open the OTP screen (HandholdingMilestoneScreen).
                    <>
                      <ZedButton title="Accept" onPress={() => onDecide('accept')} style={styles.small} testID={`${id}-accept`} />
                      <ZedButton title="Reject" onPress={() => onDecide('reject')} style={[styles.small, styles.danger]} testID={`${id}-reject`} />
                    </>
                  ) : null}
                  {due ? <ZedButton title={`Pay Milestone ${n}`} onPress={onPay} style={styles.small} testID={`${id}-pay`} /> : null}
                </View>
              ) : null}
            </View>
          </View>
        );
      })}
      <View style={styles.ms} testID={`${id}-completion`}>
        <View style={[styles.num, completed ? styles.numDone : null]}>
          <Text style={[styles.numText, completed ? { color: colors.white } : null]}>{completed ? '✓' : 4}</Text>
        </View>
        <View style={styles.mc}>
          <View style={styles.kRow}>
            <Text style={styles.k}>COMPLETION</Text>
            <Text style={styles.kState}>{completed ? 'Completed' : 'Not started'}</Text>
          </View>
          <Text style={styles.mt}>Handholding closed</Text>
        </View>
      </View>
      {!level.canPay && !level.awaitingAcceptance && level.refusal && phaseOf(level) === 'InProgress' ? (
        <Text style={styles.refusal} testID={`${id}-refusal`}>
          {level.refusal}
        </Text>
      ) : null}
    </View>
  );
}

type DecisionParams = { certification: string; name: string; milestone: number; action: MilestoneAction };

const DECISION_ERROR = 'The milestone could not be opened. Check your internet connection and try again.';

/**
 * 2026-12-16 (the user: "For the acceptance and rejection, click will route to the new screen where applicant have to enter OTP";
 * "I had a reject with OTP in MSME app too"): accept or reject a handholding milestone, as the web page
 * (msme/handholding/{level}/milestone/{n}/{action}). The OTP goes to the contact person's e-mail; a rejection needs one or more
 * of the Admin's reasons and a remark, and sends the milestone back to the Consultant Organisation's quality check.
 */
export function HandholdingMilestoneScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const { certification, name, milestone, action } = useRoute<DecisionParams>().params;
  const zedId = app.user?.MsmeDetails?.ZedId ?? '';
  const reject = action === 'reject';
  const [view, setView] = useState<MilestoneDecisionResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const [ticked, setTicked] = useState<string[]>([]);
  const [remarks, setRemarks] = useState('');
  const [sentTo, setSentTo] = useState<string | null>(null);
  const [otp, setOtp] = useState('');
  const [problem, setProblem] = useState<string | null>(null);

  const confirmText = useAppText('app.msme.handholding.acceptMilestone.confirm', { Milestone: String(milestone) });
  const declaration = confirmText?.html
    ? htmlToPlain(confirmText.html).trim()
    : `I accept the activities conducted & recommendations given in Milestone-${milestone}`;

  const load = useCallback(async () => {
    ui.showLoading();
    setError(null);
    try {
      const r = await app.api.getMilestoneDecision(certification, milestone, zedId);
      if (!isSuccess(r)) throw new Error(r.errorMessage?.trim() || DECISION_ERROR);
      setView(r);
    } catch (e) {
      setView(null);
      setError(e instanceof Error && e.message.trim() ? e.message : DECISION_ERROR);
    } finally {
      ui.hideLoading();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [app, zedId, certification, milestone]);

  useFocusEffect(
    useCallback(() => {
      void load();
    }, [load]),
  );

  const reasons = view?.reasons ?? [];
  const maxRemarks = view?.maxRemarks ?? 1000;

  /** What still stops the action, else null (as the web page). */
  const check = (): string | null => {
    if (reject) {
      if (ticked.length === 0) return 'Please tick at least one reason.';
      if (!remarks.trim()) return 'Please enter your remark.';
    } else if (!confirmed) return 'Please tick the declaration to accept the milestone.';
    if (!sentTo) return 'Please send the OTP to your e-mail first.';
    if (!/^[0-9]{6}$/.test(otp.trim())) return 'Please enter the 6-digit OTP from the e-mail.';
    return null;
  };

  const sendOtp = async () => {
    ui.showLoading();
    try {
      const r = await app.api.sendMilestoneOtp(certification, milestone, zedId, action);
      if (!isSuccess(r)) return ui.showAlert(r.errorMessage?.trim() || 'The OTP could not be sent. Please try again.');
      setSentTo(r.sentTo?.trim() || view?.otpEmail || '');
      setOtp('');
      setProblem(null);
    } catch (e) {
      ui.showAlert(e instanceof Error && e.message.trim() ? e.message : 'The OTP could not be sent. Please try again.');
    } finally {
      ui.hideLoading();
    }
  };

  const submit = async () => {
    const p = check();
    setProblem(p);
    if (p) return;
    ui.showLoading();
    try {
      if (reject) {
        const ids = reasons.filter(r => ticked.includes(r.id)).map(r => r.id);
        const r = await app.api.rejectHandholdingMilestone(certification, milestone, zedId, ids, remarks.trim(), otp.trim());
        if (!isSuccess(r)) return setProblem(r.errorMessage?.trim() || 'The milestone could not be rejected. Please try again.');
        ui.showAlert(r.message?.trim() || `Milestone ${milestone} rejected.`, null, () => nav.pop());
        return;
      }
      const r = await app.api.acceptHandholdingMilestone(certification, milestone, zedId, otp.trim());
      if (!isSuccess(r)) return setProblem(r.errorMessage?.trim() || 'The milestone could not be accepted. Please try again.');
      // 2026-11-21 (the user): each milestone paid: Accept leads to the next milestone's payment.
      if (r.next === 'Pay' && r.nextMilestone) {
        ui.toast(r.message?.trim() || `Milestone ${milestone} accepted.`, { long: true });
        nav.replace('HandholdingPayment', { certification, name, milestone: r.nextMilestone });
        return;
      }
      ui.showAlert(r.message?.trim() || `Milestone ${milestone} accepted.`, null, () => nav.pop());
    } catch (e) {
      setProblem(e instanceof Error && e.message.trim() ? e.message : 'Please try again.');
    } finally {
      ui.hideLoading();
    }
  };

  const title = `${reject ? 'Reject' : 'Accept'} Milestone ${milestone}`;
  return (
    <ScreenFrame title={title} backBar={{ zedId, onBack: () => nav.pop() }} testID="handholding-milestone">
      {error != null ? (
        <View style={{ flex: 1 }} testID="handholding-milestone-error">
          <View style={styles.centre}>
            <Text style={styles.message}>{error}</Text>
          </View>
          <LegacyFooter onBack={() => nav.pop()} proceedTitle="RETRY" onProceed={() => void load()} backTestID="decision-back" proceedTestID="decision-retry" />
        </View>
      ) : view == null ? null : !view.waiting ? (
        <View style={styles.centre} testID="decision-not-waiting">
          <Text style={styles.message}>{`Milestone ${milestone} is not waiting for your acceptance.`}</Text>
        </View>
      ) : (
        <ScrollView contentContainerStyle={{ padding: dimens.padding2 }} keyboardShouldPersistTaps="handled">
          <View style={styles.oldCard}>
            <Text style={styles.cardTitle}>{`${view.levelName ?? name} Handholding Support`}</Text>
            <Text style={styles.milestoneTitle}>{`Milestone ${milestone}: ${view.milestoneName ?? milestoneTitle(milestone)}`}</Text>

            {reject ? (
              <>
                <Text style={styles.label}>Reasons for rejection *</Text>
                <Text style={styles.hint}>Tick every reason that applies.</Text>
                {reasons.map(r => (
                  <CheckBox
                    key={r.id}
                    label={r.text}
                    checked={ticked.includes(r.id)}
                    onChange={c => setTicked(t => reasons.map(x => x.id).filter(x => (x === r.id ? c : t.includes(x))))}
                    testID={`decision-reason-${r.id}`}
                  />
                ))}
                <Text style={styles.label}>Remark *</Text>
                <ZedTextInput
                  value={remarks}
                  onChangeText={setRemarks}
                  multiline
                  maxLength={maxRemarks}
                  placeholder="Tell your Consultant Organisation what needs to be done again"
                  style={styles.remarks}
                  testID="decision-remarks"
                />
                <Text style={styles.count}>{`${remarks.length} of ${maxRemarks} characters`}</Text>
                <Text style={styles.note}>
                  The milestone goes back to your Consultant Organisation for quality check with your reasons and remark. Your handholding is not cancelled.
                </Text>
              </>
            ) : (
              <View style={{ marginTop: dimens.padding2 }}>
                <CheckBox label={declaration} checked={confirmed} onChange={setConfirmed} testID="decision-declaration" />
              </View>
            )}

            <Text style={styles.label}>Confirm with OTP</Text>
            {view.otpEmail ? (
              <>
                <Text style={styles.hint} testID="decision-otp-email">{`The OTP is sent to your contact person's e-mail: ${view.otpEmail}`}</Text>
                <ZedButton title={sentTo ? 'Resend OTP' : 'Send OTP'} onPress={() => void sendOtp()} allCaps={false} small testID="decision-send-otp" />
                {sentTo ? (
                  <>
                    <ZedTextInput
                      value={otp}
                      onChangeText={v => setOtp(v.replace(/[^0-9]/g, ''))}
                      keyboardType="number-pad"
                      maxLength={6}
                      placeholder="6-digit OTP"
                      style={styles.otp}
                      testID="decision-otp"
                    />
                    <Text style={styles.sent}>{`OTP sent to ${sentTo}. It is valid for 10 minutes.`}</Text>
                  </>
                ) : null}
              </>
            ) : (
              <Text style={styles.refusal}>No contact e-mail is registered for your unit. Please contact zed.support@qcin.org.</Text>
            )}

            {problem ? (
              <Text style={styles.refusal} testID="decision-problem">
                {problem}
              </Text>
            ) : null}
            <ZedButton
              title={title}
              onPress={() => void submit()}
              disabled={!view.otpEmail}
              style={[{ marginTop: dimens.padding4 }, reject ? styles.danger : null]}
              testID="decision-submit"
            />
          </View>
        </ScrollView>
      )}
    </ScreenFrame>
  );
}

type PaymentParams = { certification: string; name: string; milestone: number };
type Receipt = { amount: string; orderId: string | null; at: Date };

/** The payment of a level's milestone due: disclaimer, instructions, options with the question, summary, checkout, result. */
export function HandholdingPaymentScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const { certification, name, milestone } = useRoute<PaymentParams>().params;
  const zedId = app.user?.MsmeDetails?.ZedId ?? '';
  const [page, setPage] = useState(0);
  const [response, setResponse] = useState<PaymentDetailsResponse | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [answer, setAnswer] = useState<CoAnswer>(NO_CO_ANSWER);
  const [success, setSuccess] = useState<boolean | null>(null);
  const [receipt, setReceipt] = useState<Receipt | null>(null);

  const loadFee = async () => {
    ui.showLoading();
    setLoadError(null);
    try {
      const r = await app.api.getConsultancyPaymentDetails(certification, zedId);
      if (r?.WithOutCoupon?.[0] == null) {
        setResponse(null);
        setLoadError(r?.errorMessage?.trim() || FEE_ERROR);
      } else setResponse(r);
    } catch (e) {
      setResponse(null);
      setLoadError(e instanceof Error && e.message.trim() ? e.message : FEE_ERROR);
    } finally {
      ui.hideLoading();
    }
  };

  React.useEffect(() => {
    void loadFee();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const onBack = () => {
    if (page > 0 && !(page === 3 && success)) setPage(page === 3 ? 2 : page - 1);
    else nav.pop();
  };
  useBackHandler(() => {
    onBack();
    return true;
  });

  /** Milestone 1: the answer must be given (and an organisation chosen with Yes); its fields go with the request. */
  const complete = (req: PaymentTokenRequest): PaymentTokenRequest | null => {
    if (milestone !== 1) return req;
    const problem = coAnswerProblem(answer);
    if (problem) {
      ui.showAlert(problem);
      return null;
    }
    return { ...req, ...coAnswerFields(answer) };
  };

  const pay = async (request: PaymentTokenRequest) => {
    ui.showLoading();
    try {
      const amount = request.Amount.trim() === '' ? NaN : Number(request.Amount);
      if (!Number.isFinite(amount)) return ui.showAlert(AMOUNT_ERROR);
      if (amount === 0) {
        const r = await app.api.submitConsultancyZeroPayment(request);
        if (!isSuccess(r)) return ui.showAlert(r.errorMessage ?? 'Error occurred while while processing request, please try again');
        setReceipt({ amount: '0', orderId: null, at: new Date() });
        setSuccess(true);
        setPage(3);
      } else {
        const r = await app.api.getConsultancyPaymentToken(request);
        if (!isSuccess(r)) return ui.showAlert(r.errorMessage ?? 'Error occurred while getting data');
        ui.hideLoading();
        const result = await startCheckout(checkoutOrder(r, app.user?.MsmeDetails, certification, app.api.site, { milestone }));
        if (result.outcome === 'cancel') ui.toast('Transaction cancelled', { long: true });
        else if (result.outcome === 'error') ui.showAlert(result.error?.trim() ? result.error : PAYMENT_ERROR);
        else if (!result.status && result.description) ui.showAlert(result.description);
        else {
          setReceipt({ amount: request.Amount, orderId: r.orderId ?? null, at: new Date() });
          setSuccess(isPaid(result));
          setPage(3);
        }
      }
    } catch (e) {
      ui.showAlert(e instanceof Error ? e.message : 'Error occurred while getting data');
    } finally {
      ui.hideLoading();
    }
  };

  const fee = response?.WithOutCoupon?.[0] ?? null;
  const title = page === 3 ? (success ? 'Success' : 'Failure') : 'Handholding Payment';
  return (
    <ScreenFrame title={title} backBar={{ zedId, onBack }} testID="handholding-payment">
      {loadError != null ? (
        <FeeError message={loadError} onBack={() => nav.pop()} onRetry={() => void loadFee()} />
      ) : response == null ? null : page === 0 ? (
        <TextPage title="Disclaimer" textKey="app.msme.handholding.payment.disclaimer" onBack={onBack} onProceed={() => setPage(1)} />
      ) : page === 1 ? (
        <TextPage title="Instructions" textKey="app.msme.handholding.payment.instructions" onBack={onBack} onProceed={() => setPage(2)} />
      ) : page === 2 ? (
        <DetailsPage
          type={certification as CertificationType}
          response={response}
          zedId={zedId}
          onBack={onBack}
          onPay={req => void pay(req)}
          feeLabel="Handholding Fee"
          notes={[`Milestone ${milestone}: ${milestoneTitle(milestone)}`, ...handholdingNotes(fee, name)]}
          complete={complete}>
          {milestone === 1 ? (
            <View style={{ marginTop: dimens.padding2 }}>
              <Text style={styles.sectionTitle}>Consultant Organisation</Text>
              <CoAssistQuestion value={answer} onChange={setAnswer} load={() => app.api.getConsultantOrganisations(certification, zedId)} />
              <Text style={styles.help}>If yes, choose it: milestone 1 is allotted to it. If no, a Consultant Organisation is allotted to you.</Text>
            </View>
          ) : null}
        </DetailsPage>
      ) : (
        <ResultPage
          name={name}
          milestone={milestone}
          success={!!success}
          receipt={receipt}
          assisted={answer.assisted}
          onDone={() => nav.pop()}
          onDashboard={() => nav.reset([{ name: 'Dashboard' }])}
          onRetry={() => setPage(2)}
        />
      )}
    </ScreenFrame>
  );
}

function ResultPage({
  name,
  milestone,
  success,
  receipt,
  assisted,
  onDone,
  onDashboard,
  onRetry,
}: {
  name: string;
  milestone: number;
  success: boolean;
  receipt: Receipt | null;
  assisted: CoAnswer['assisted'];
  onDone: () => void;
  onDashboard: () => void;
  onRetry: () => void;
}) {
  const failure = useAppText('app.msme.payment.failure', { Certification: `${name} Handholding` });
  const next =
    milestone !== 1
      ? `Milestone ${milestone} has started with your Consultant Organisation.`
      : assisted === 'yes'
        ? 'Milestone 1 is allotted to the Consultant Organisation you chose. It will contact you.'
        : 'A Consultant Organisation will be allotted to you. It will contact you.';
  return (
    <View style={{ flex: 1, backgroundColor: colors.white }} testID={success ? 'handholding-payment-success' : 'handholding-payment-failure'}>
      <ScrollView contentContainerStyle={styles.result}>
        <View style={[styles.badgeOuter, { backgroundColor: success ? colors.appColor3 : colors.ncBackground }]}>
          <View style={[styles.badgeInner, { backgroundColor: success ? colors.appColor : colors.ncRed }]}>
            <Text style={styles.badgeMark}>{success ? '✓' : '!'}</Text>
          </View>
        </View>
        <Text style={styles.resultTitle}>{success ? 'Payment successful' : 'Payment not completed'}</Text>
        <Text style={styles.levelChip}>{`${name} Handholding: Milestone ${milestone}`}</Text>
        {success && receipt ? (
          <View style={styles.receipt} testID="handholding-receipt">
            <Row label="Amount paid" value={`₹ ${receipt.amount}`} />
            {receipt.orderId ? <Row label="Order ID" value={receipt.orderId} /> : null}
            <Row
              label="Date"
              value={receipt.at.toLocaleString('en-IN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false })}
            />
          </View>
        ) : null}
        <Text style={styles.resultText} testID="handholding-result-message">
          {success ? next : failure ? htmlToPlain(failure.html).trim() : ''}
        </Text>
      </ScrollView>
      <View style={styles.resultButtons}>
        {success ? (
          <ZedButton title="Back to Handholding Support" onPress={onDone} testID="handholding-done" />
        ) : (
          <ZedButton title="Retry Payment" onPress={onRetry} testID="handholding-retry-pay" />
        )}
        <ZedButton title="Back to Dashboard" style={styles.outlineButton} textStyle={{ color: colors.appColorDark }} onPress={onDashboard} testID="handholding-dashboard" />
      </View>
    </View>
  );
}

function Row({ label, value }: { label: string; value: string }) {
  return (
    <View style={styles.receiptRow}>
      <Text style={styles.receiptLabel}>{label}</Text>
      <Text style={styles.receiptValue}>{value}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  centre: { flex: 1, justifyContent: 'center', padding: dimens.padding4 },
  message: { textAlign: 'center', fontSize: dimens.textSize, color: colors.black },
  oldCard: { margin: dimens.padding2, padding: dimens.padding4, borderWidth: 1, borderColor: colors.green, borderRadius: dimens.padding2, backgroundColor: colors.white },
  // 2026-12-17: the level cards and milestones (the approved design, as the web page).
  page: { padding: dimens.padding3, backgroundColor: '#f7f7f7' },
  lead: { fontSize: 13, color: '#5b5f62', marginHorizontal: 2, marginBottom: dimens.padding3, lineHeight: 18 },
  card: { backgroundColor: colors.white, borderWidth: 1, borderColor: '#d6e3e4', borderRadius: 12, padding: 12, marginBottom: 10 },
  cardSelected: { borderWidth: 2, borderColor: colors.appColorDark },
  cardLocked: { borderStyle: 'dashed', borderColor: '#b9c4c6', backgroundColor: '#fbfcfc' },
  top: { flexDirection: 'row', alignItems: 'center', gap: 10 },
  logo: { width: 44, height: 44, borderRadius: 22 },
  logoLocked: { opacity: 0.5 },
  for: { fontSize: 11, letterSpacing: 1, color: colors.labelColor, fontWeight: 'bold' },
  name: { fontSize: 17, fontWeight: 'bold', color: colors.textColor },
  chip: { alignSelf: 'flex-start', fontSize: 11, fontWeight: 'bold', borderRadius: 10, paddingHorizontal: 9, paddingVertical: 2, marginTop: 3, overflow: 'hidden' },
  chipNew: { backgroundColor: '#eceeef', color: '#5b5f62' },
  chipLock: { backgroundColor: '#eceeef', color: '#5b5f62' },
  chipProgress: { backgroundColor: '#dff0f1', color: '#2b6d73' },
  chipDone: { backgroundColor: '#e2f4e6', color: '#2e7d43' },
  apply: { margin: 0, paddingHorizontal: 12, minHeight: 36 },
  ghost: { backgroundColor: colors.white, borderWidth: 1.5, borderColor: colors.appColorDark },
  ghostText: { color: colors.appColorDark },
  lockNote: { marginTop: 10, backgroundColor: '#eef1f2', borderRadius: 8, padding: 10, fontSize: 13, color: '#3A3C3E', lineHeight: 18 },
  steps: { flexDirection: 'row', justifyContent: 'space-between', marginTop: 12, marginHorizontal: 4 },
  stepLine: { position: 'absolute', top: 7, left: 14, right: 14, height: 2, backgroundColor: '#d6dcdd' },
  step: { width: '25%', alignItems: 'center' },
  stepDot: { width: 14, height: 14, borderRadius: 7, borderWidth: 2, borderColor: '#b6c0c2', backgroundColor: colors.white, marginBottom: 4 },
  stepOn: { backgroundColor: '#2e9d58', borderColor: '#2e9d58' },
  stepNow: { borderColor: colors.appColorDark },
  stepText: { fontSize: 11, color: '#5b5f62' },
  stepTextOn: { color: '#2e7d43', fontWeight: '600' },
  stepTextNow: { color: colors.appColorDark, fontWeight: 'bold' },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 6, marginTop: 14, marginBottom: 8, marginHorizontal: 2 },
  section: { fontSize: 15, fontWeight: 'bold', color: colors.textColor, flexShrink: 1 },
  sectionAlone: { marginTop: 14, marginBottom: 8, marginHorizontal: 2 },
  sectionLink: { fontSize: 13, color: colors.appColorDark, fontWeight: '600' },
  ms: { flexDirection: 'row', gap: 10, marginBottom: 8 },
  num: { width: 26, height: 26, borderRadius: 13, borderWidth: 2, borderColor: '#b6c0c2', backgroundColor: colors.white, alignItems: 'center', justifyContent: 'center' },
  numDone: { backgroundColor: '#2e9d58', borderColor: '#2e9d58' },
  numDue: { borderColor: '#d38a12' },
  numText: { fontWeight: 'bold', fontSize: 12, color: '#5b5f62' },
  dueText: { color: '#b06d00' },
  mc: { flex: 1, backgroundColor: colors.white, borderWidth: 1, borderColor: '#e1e6e7', borderRadius: 10, padding: 10 },
  mcDue: { backgroundColor: '#fff8ea', borderColor: '#f0d39a' },
  kRow: { flexDirection: 'row', justifyContent: 'space-between', flexWrap: 'wrap', gap: 4 },
  k: { fontSize: 11, letterSpacing: 0.8, fontWeight: 'bold', color: colors.labelColor },
  kState: { fontSize: 11, fontWeight: '600', color: '#5b5f62' },
  mt: { fontSize: 14, fontWeight: 'bold', color: colors.textColor, marginTop: 3 },
  mb: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 8 },
  small: { margin: 0, paddingHorizontal: 12, minHeight: 34 },
  earlier: { backgroundColor: colors.white, borderWidth: 1, borderColor: '#e1e6e7', borderRadius: 10, padding: 10, marginBottom: 8 },
  earlierTitle: { fontWeight: 'bold', fontSize: 14, color: colors.textColor, marginBottom: 4 },
  reportRow: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 8, borderTopWidth: 1, borderTopColor: '#eef1f2', paddingVertical: 7 },
  reportName: { flex: 1, fontSize: 13, color: colors.textColor },
  reportLink: { color: colors.appColorDark, fontWeight: 'bold', fontSize: 13 },
  cardTitle: { fontSize: 17, fontWeight: 'bold', color: colors.appColorDark, marginBottom: dimens.padding2 },
  milestone: { flexDirection: 'row', alignItems: 'flex-start', paddingVertical: dimens.padding1 },
  dot: { width: 28, height: 28, borderRadius: 14, borderWidth: 1.5, borderColor: colors.appColor, alignItems: 'center', justifyContent: 'center', marginRight: dimens.padding2 },
  dotDone: { backgroundColor: colors.appColor },
  dotDue: { backgroundColor: colors.appColorDark, borderColor: colors.appColorDark },
  dotText: { fontWeight: 'bold', color: colors.appColorDark },
  milestoneTitle: { fontWeight: 'bold', color: colors.black, fontSize: dimens.textSize14 },
  milestoneText: { color: colors.textColor, fontSize: 13 },
  milestoneState: { color: colors.labelColor, fontSize: 12, marginTop: 2 },
  refusal: { marginTop: dimens.padding2, color: colors.couponBorder, fontSize: dimens.textSize14 },
  sectionTitle: { fontSize: 16, fontWeight: 'bold', color: colors.black, marginHorizontal: dimens.padding2, marginBottom: dimens.padding1 },
  help: { color: colors.labelColor, fontSize: 12, marginHorizontal: dimens.padding2, marginBottom: dimens.padding2 },
  result: { alignItems: 'center', padding: dimens.padding4, paddingTop: 36 },
  badgeOuter: { width: 96, height: 96, borderRadius: 48, alignItems: 'center', justifyContent: 'center' },
  badgeInner: { width: 64, height: 64, borderRadius: 32, alignItems: 'center', justifyContent: 'center' },
  badgeMark: { color: colors.white, fontSize: 32, fontWeight: 'bold' },
  resultTitle: { fontSize: 22, fontWeight: 'bold', color: colors.black, marginTop: dimens.padding4 },
  levelChip: {
    marginTop: dimens.padding2,
    borderWidth: 1.5,
    borderColor: colors.appColorDark,
    color: colors.appColorDark,
    borderRadius: 14,
    paddingHorizontal: 12,
    paddingVertical: 3,
    fontWeight: 'bold',
    overflow: 'hidden',
  },
  receipt: { alignSelf: 'stretch', backgroundColor: colors.lightGrey2, borderRadius: 10, padding: dimens.padding3, marginTop: dimens.padding4 },
  receiptRow: { flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 3 },
  receiptLabel: { color: colors.labelColor, fontSize: 14 },
  receiptValue: { color: colors.black, fontSize: 14, fontWeight: 'bold' },
  resultText: { fontSize: 15, color: colors.darkGrey2, textAlign: 'center', marginTop: dimens.padding4, lineHeight: 22 },
  resultButtons: { padding: dimens.padding4, gap: dimens.padding2, backgroundColor: colors.white },
  outlineButton: { backgroundColor: colors.white, borderWidth: 1.5, borderColor: colors.appColor },
  decide: { marginTop: dimens.padding2, gap: dimens.padding1 },
  decideButton: { margin: 0 },
  danger: { backgroundColor: '#B0362B' },
  label: { fontWeight: 'bold', color: colors.textColor, fontSize: dimens.textSize14, marginTop: dimens.padding4, marginBottom: dimens.padding1 },
  hint: { color: colors.labelColor, fontSize: 13, marginBottom: dimens.padding1 },
  remarks: { borderWidth: 1, borderColor: colors.labelColor, borderRadius: 6, minHeight: 110, textAlignVertical: 'top', padding: dimens.padding2, fontSize: dimens.textSize14, color: colors.black },
  count: { alignSelf: 'flex-end', color: colors.labelColor, fontSize: 12, marginTop: 2 },
  note: { marginTop: dimens.padding2, padding: dimens.padding2, borderRadius: 8, backgroundColor: colors.appColor3, color: colors.textColor, fontSize: 13 },
  otp: { borderWidth: 1, borderColor: colors.labelColor, borderRadius: 6, padding: dimens.padding2, fontSize: 18, letterSpacing: 4, marginTop: dimens.padding2, color: colors.black },
  sent: { color: colors.appColorDark, fontSize: 13, marginTop: dimens.padding1 },
});
