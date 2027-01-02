import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { fileUri, removePhoto, useBackHandler, useNavigation, useRoute, useUi, viewPhoto } from '@zed/shared';
import { useSa } from '../app/context';
import { useSaPhotoCapture } from '../photo/capture';
import {
  addActionsToPlan,
  answerLabel,
  autoReviewAnswer,
  baselineCounts,
  baselineState,
  checkpointOptions,
  checkpointProblem,
  conformanceOf,
  gapPoints,
  actionItems,
  initialAnswers,
  initialReviewAnswers,
  itemsState,
  markReviewItem,
  parameterState,
  plannedFrom,
  proposedOf,
  remarkPoints,
  requirementCode,
  reviewChoices,
  reviewOptions,
  stageOf,
  stageOptions,
  yesRemarks,
  type CheckpointStage,
  type RequirementState,
} from '../checkpoints';
import {
  NO,
  onRequirementUpdated,
  optionalOnly,
  parameterNo,
  PARTIAL,
  YES,
  type AllottedParameters,
  type AssessmentDetails,
  type BaselineDiagnosticStudyData,
  type CheckpointAnswer,
  type CheckpointEvidence,
  type ConsultantPhoto,
  type Option,
  type RequirementDetails,
} from '../models';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { useT, type T } from '../content/texts';
import { usePresentPhotos } from '../ui/inputs';
import { C, Card, HeroHeader, Page, ProgressBar, ProgressRing, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import { BulletComments, bulletText, useBulletComment } from './MeetingScreens';
import { moduleData, moduleTitle } from './ModuleScreens';

/** The modules answered checkpoint-wise on the checklist: the baseline (milestone 1) and the progress reviews (2, 3). */
export type ChecklistModule = 'baselineDiagnostic' | 'progressReview';

/** Each checkpoint's remarks (its points joined as "• point" lines); the server keeps up to 1000 characters. */
export const REMARKS_MAX = 500;
/** As ZED SA: photos a checkpoint takes when the Admin listed no evidence for it (at least one for Yes). */
export const FREE_PHOTOS_MAX = 5;
/** As ZED SA: photos of one listed evidence. */
export const LISTED_PHOTOS_MAX = 3;
/** 2027-01-02 (rule 77): both as the Admin had set them when the handholding was paid; those above from an older server. */
export function photoLimits(d: Pick<AssessmentDetails, 'evidencePhotoLimits'> | null | undefined): { listed: number; free: number } {
  const of = (v: number | null | undefined, standard: number) => (Number.isInteger(v) && v! >= 1 ? v! : standard);
  return { listed: of(d?.evidencePhotoLimits?.listed, LISTED_PHOTOS_MAX), free: of(d?.evidencePhotoLimits?.free, FREE_PHOTOS_MAX) };
}
/** The requirement's remarks the server keeps (CheckpointAnswers.MaxRequirementRemarks). */
const REQUIREMENT_REMARKS_MAX = 2000;

const requirementsOf = (p: AllottedParameters | null | undefined) => (p?.requirements ?? []).filter((q): q is RequirementDetails => !!q);

/** Where a requirement's entries are kept until it is submitted (the same key as the requirement pages' drafts, audit M1). */
export const baselineDraftKey = (p: AllottedParameters, parameterIndex: number, q: RequirementDetails, requirementIndex: number) =>
  `${p.parameterId ?? parameterIndex}:${q.id}:${requirementIndex}`;

/** The answers shown for a requirement: those kept on the phone (Back keeps them), else the saved / server ones. */
function shownAnswers(data: BaselineDiagnosticStudyData, p: AllottedParameters, pi: number, q: RequirementDetails, qi: number, stage: CheckpointStage): CheckpointAnswer[] {
  const start = initialAnswers(q, stage);
  const kept = data.drafts?.[baselineDraftKey(p, pi, q, qi)]?.answers;
  return kept ? start.map(a => kept.find(k => k.id === a.id) ?? a) : start;
}

/**
 * A requirement's code on the checklist ("<parameter number>.<n>"), numbered as allotted: a progress review drops the
 * requirements confirmed before, and the others keep their numbers.
 */
export function checklistCode(d: AssessmentDetails | null | undefined, p: AllottedParameters, q: RequirementDetails, index: number): string {
  const allotted = d?.allottedParameters?.find(x => !!x && x.parameterId === p.parameterId);
  const at = allotted?.requirements?.findIndex(x => !!x && String(x.id) === String(q.id)) ?? -1;
  return requirementCode(parameterNo(p), at >= 0 ? at : index);
}

/**
 * 2026-12-04: the checklist's colours and labels of a requirement / parameter state (text keys); "Gap identified" for an NC.
 * 2026-12-07 (approved colours): white cards; the number badge, the chip and the count in the state's colour
 * (2026-12-08, the user: no coloured side or top lines); In progress amber everywhere; Pending the light app colour instead of grey.
 */
const STATE: Record<RequirementState, { value: string; label: string }> = {
  conforms: { value: C.success, label: 'checklist.conforms' },
  inProgress: { value: C.warning, label: 'checklist.inProgress' },
  gap: { value: C.danger, label: 'checklist.gap' },
  pending: { value: C.primaryDark, label: 'checklist.pending' },
};
const CHIP: Record<RequirementState, { bg: string; fg: string }> = {
  conforms: { bg: C.successBg, fg: C.successText },
  inProgress: { bg: C.warningBg, fg: C.warningText },
  gap: { bg: C.dangerBg, fg: C.dangerText },
  pending: { bg: C.primaryBg, fg: C.primaryDark },
};

function StateChip({ state, label, testID }: { state: RequirementState; label?: string; testID?: string }) {
  const t = useT();
  const c = CHIP[state];
  return (
    <View style={[styles.chip, { backgroundColor: c.bg }]}>
      <Text style={[styles.chipText, { color: c.fg }]} testID={testID}>
        {label ?? t(STATE[state].label)}
      </Text>
    </View>
  );
}

/**
 * 2026-12-04 (approved redesign, as ZED SA's checklist): the Baseline Diagnostic Study. A summary (the share of requirements
 * decided, Conforms / In progress / Gap identified / Pending, checkpoints answered), then one card per parameter coloured by its
 * state, with its requirements; a requirement opens its checkpoints one per screen (CheckpointFlow; a requirement without
 * checkpoints keeps its page). Submit at the end, with the section's rules as before (`onSubmit`, grey while nothing is ready).
 */
export function BaselineChecklist({ module = 'baselineDiagnostic', stage = 'baseline', data, ready, onSubmit, title, subtitle, onBack }: {
  /** 2026-12-04: the progress reviews (milestones 2 and 3) use the same checklist, with the checkpoints still to answer. */
  module?: ChecklistModule;
  stage?: CheckpointStage;
  data: BaselineDiagnosticStudyData;
  ready: boolean;
  onSubmit: () => void;
  title: string;
  subtitle: string;
  onBack: () => void;
}) {
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const all = (data.parameters ?? []).filter((p): p is AllottedParameters => !!p);
  const answersOf = (p: AllottedParameters, q: RequirementDetails) => shownAnswers(data, p, data.parameters.indexOf(p), q, requirementsOf(p).indexOf(q), stage);
  const statesOf = (p: AllottedParameters) => requirementsOf(p).map(q => baselineState(q, answersOf(p, q), stage));
  // The first parameter not finished starts open.
  const [open, setOpen] = useState<Set<number>>(() => {
    const first = all.findIndex(p => statesOf(p).some(s => s === 'pending' || s === 'inProgress'));
    return new Set([first >= 0 ? first : 0]);
  });
  const states = all.flatMap(statesOf);
  const counts = { conforms: 0, inProgress: 0, gap: 0, pending: 0 } as Record<RequirementState, number>;
  states.forEach(s => (counts[s] += 1));
  const decided = counts.conforms + counts.gap;
  const cps = all
    .flatMap(p => requirementsOf(p).map(q => baselineCounts(q, answersOf(p, q), stage)))
    .reduce((a, c) => ({ answered: a.answered + c.answered, total: a.total + c.total }), { answered: 0, total: 0 });
  const share = states.length ? decided / states.length : 0;

  // 2026-12-14 (the user): a progress review answers each requirement on one screen ("Is proposed activity completed").
  const review = stage !== 'baseline';
  const openRequirement = (p: AllottedParameters, q: RequirementDetails) => {
    const parameterIndex = data.parameters.indexOf(p);
    const requirementIndex = (p.requirements ?? []).indexOf(q);
    if (review) nav.push('ReviewRequirement', { parameterIndex, requirementIndex });
    else if (stageOptions(q, stage).length > 0) nav.push('CheckpointFlow', { module, parameterIndex, requirementIndex });
    else nav.push('Requirements', { module, parameterIndex, start: requirementIndex });
  };
  /** A requirement's line under its title: its checkpoints answered (baseline) or its proposed activity's answer (review). */
  // 2026-12-15 (approved design): a review requirement with checkpoints counts them, as the baseline.
  const reviewCheckpoints = review && all.some(p => requirementsOf(p).some(q => reviewOptions(q, stage).length > 0));
  const metaOf = (q: RequirementDetails, c: { answered: number; total: number }) =>
    !review || reviewOptions(q, stage).length > 0
      ? t('checklist.checkpointsOf', { Answered: c.answered, Total: c.total })
      : q.isProposedActivityCompleted
        ? t('checklist.proposedAnswer', { Answer: answerLabel(t, q.isProposedActivityCompleted) })
        : t('checklist.proposedNone');

  const toggle = (i: number) =>
    setOpen(s => {
      const next = new Set(s);
      if (next.has(i)) next.delete(i);
      else next.add(i);
      return next;
    });

  return (
    <Page testID="module">
      <HeroHeader title={title} subtitle={subtitle} onBack={onBack} />
      {/* The Submit at the end scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[styles.pageContent, { paddingBottom: 32 + bottomInset }]}>
        <Card testID="checklist-summary">
          <View style={styles.summaryHead}>
            <ProgressRing value={share} label={`${Math.round(share * 100)}%`} testID="checklist-percent" />
            <View style={styles.flex}>
              <Text style={styles.summaryOf} testID="checklist-of">
                {t('checklist.requirementsOf', { Done: decided, Total: states.length })}
              </Text>
              <Text style={styles.cpLine} testID="checklist-checkpoints">
                {review && !reviewCheckpoints ? t('checklist.reviewAnswered', { Answered: cps.answered, Total: cps.total }) : t('checklist.checkpoints', { Answered: cps.answered, Total: cps.total })}
              </Text>
            </View>
          </View>
          <View style={styles.boxes}>
            {(['conforms', 'inProgress', 'gap', 'pending'] as RequirementState[]).map(s => (
              <View key={s} style={styles.box} testID={`count-${s}`}>
                <Text style={[styles.boxValue, { color: STATE[s].value }]} testID={`count-${s}-value`}>
                  {String(counts[s])}
                </Text>
                <Text style={styles.boxLabel}>{t(STATE[s].label)}</Text>
              </View>
            ))}
          </View>
        </Card>
        <View style={styles.infoNote}>
          <ZIcon name="info" size={16} color={C.primaryDark} />
          <Text style={styles.noteText}>{review ? t('checklist.reviewNote') : t('checklist.note')}</Text>
        </View>
        {all.map((p, i) => (
          <ParameterCard
            key={`${p.parameterId}-${i}`}
            p={p}
            number={parameterNo(p) || String(i + 1)}
            reqStates={statesOf(p)}
            metas={requirementsOf(p).map(q => metaOf(q, baselineCounts(q, answersOf(p, q), stage)))}
            codeOf={(q, j) => checklistCode(app.details, p, q, j)}
            expanded={open.has(i)}
            onToggle={() => toggle(i)}
            onOpen={q => openRequirement(p, q)}
            testID={`module-param-${i}`}
          />
        ))}
        <ZButton title={t('common.submit')} onPress={onSubmit} variant={ready ? 'primary' : 'ghost'} style={[styles.submit, !ready && styles.grey]} testID="module-footer-proceed" />
      </ZScroll>
    </Page>
  );
}

/** A parameter: the band in its state's colour (number or tick, name, progress, chip), and its requirements when open. */
function ParameterCard({
  p,
  number,
  reqStates,
  metas,
  codeOf,
  expanded,
  onToggle,
  onOpen,
  testID,
}: {
  p: AllottedParameters;
  /** The parameter's number on screen: its "Shown as", else its code (migration 0126). */
  number: string;
  reqStates: RequirementState[];
  /** Each requirement's line under its title. */
  metas: string[];
  codeOf: (q: RequirementDetails, index: number) => string;
  expanded: boolean;
  onToggle: () => void;
  onOpen: (q: RequirementDetails) => void;
  testID: string;
}) {
  const t = useT();
  const reqs = requirementsOf(p);
  const state = parameterState(reqStates);
  const done = reqStates.filter(s => s === 'conforms' || s === 'gap').length;
  const gaps = reqStates.filter(s => s === 'gap').length;
  return (
    <View style={styles.paramCard} testID={testID}>
      <Pressable style={[styles.band, expanded && reqs.length > 0 && styles.bandOpen]} onPress={onToggle} accessibilityRole="button" accessibilityState={{ expanded }} testID={`${testID}-header`}>
        <View style={[styles.numBox, { backgroundColor: state === 'conforms' ? C.success : CHIP[state].bg }]}>
          {state === 'conforms' ? (
            <ZIcon name="check" size={16} color={C.tInverse} strokeWidth={2.8} />
          ) : (
            <Text style={[styles.numText, { color: CHIP[state].fg }]} testID={`${testID}-number`}>
              {number}
            </Text>
          )}
        </View>
        <View style={styles.flex}>
          <Text style={styles.paramName} testID={`${testID}-name`}>
            {p.parameterName}
          </Text>
          <View style={styles.paramProgressRow}>
            <View style={styles.paramTrack}>
              <ProgressBar value={reqs.length ? done / reqs.length : 0} height={6} />
            </View>
            <Text style={styles.paramDone} testID={`${testID}-done`}>
              {t('checklist.doneOf', { Done: done, Total: reqs.length })}
            </Text>
          </View>
        </View>
        <View style={styles.paramChips}>
          {gaps > 0 ? <StateChip state="gap" label={t('checklist.gapCount', { Count: gaps })} testID={`${testID}-gaps`} /> : null}
          {state !== 'gap' ? <StateChip state={state} testID={`${testID}-state`} /> : null}
        </View>
        <ZIcon name={expanded ? 'chevron-down' : 'chevron-right'} size={18} color={C.primary} />
      </Pressable>
      {expanded
        ? reqs.map((q, j) => {
            const title = q.questionDescription?.trim() || (q.options ?? []).find(o => o?.label?.trim())?.label || t('checklist.requirementFallback', { Number: j + 1 });
            const code = codeOf(q, j);
            return (
              <Pressable key={`${q.id}-${j}`} style={[styles.reqRow, j === reqs.length - 1 && styles.reqRowLast]} onPress={() => onOpen(q)} testID={`${testID}-req-${j}`}>
                <View style={styles.flex}>
                  <Text style={styles.clause}>{code}</Text>
                  <Text style={styles.reqTitle}>{title}</Text>
                  <Text style={styles.reqMeta} testID={`${testID}-req-${j}-checkpoints`}>
                    {metas[j]}
                  </Text>
                </View>
                {/* 2026-11-08: the Admin's video for the requirement. */}
                <RequirementVideoButton url={q.videoUrl} code={code} style={styles.reqVideo} />
                <StateChip state={reqStates[j]!} testID={`${testID}-req-${j}-status`} />
                <ZIcon name="chevron-right" size={18} color={C.tMuted} />
              </Pressable>
            );
          })
        : null}
    </View>
  );
}

type StepErrors = { answer?: string; evidence?: string; remarks?: string; proposed?: string };

const ANSWER_FILL: Record<string, string> = { [YES]: C.success, [PARTIAL]: C.warning, [NO]: C.danger };
const ANSWER_LABEL: Record<string, string> = { [YES]: 'checkpoint.answer.yes', [PARTIAL]: 'checkpoint.answer.partial', [NO]: 'checkpoint.answer.no' };
/** The progress review's earlier sections of a requirement (its page's VIEW rows). */
const REVIEW_ROWS = ['baselineDiagnostic', 'handholdingActionPlan', 'technologyIntervention'] as const;

/** The name a listed evidence's photos carry (its Admin name, else "Evidence n"). */
const evidenceLabel = (t: T, e: { name?: string | null }, i: number) => e.name?.trim() || t('cpflow.evidenceNo', { Number: i + 1 });

/** The first listed evidence a Yes still waits for; an optional one never (rule 63). */
const missingEvidence = (t: T, listed: readonly CheckpointEvidence[], own: readonly ConsultantPhoto[]) =>
  listed.map((e, i) => ({ label: evidenceLabel(t, e, i), optional: e.optional === true })).find(e => !e.optional && !own.some(p => p.name === e.label))?.label;

/**
 * 2026-12-04 (approved redesign, as ZED SA's CheckpointFlow): a baseline requirement answered one checkpoint per screen. Yes /
 * Partial / No, then the evidence (Yes: required, each evidence the Admin listed captured, else at least one of up to five free
 * photos; Partial: optional; No: none) and the remarks as points with voice typing (required; "Gap identified" for Partial / No,
 * whose actions are planned in the Handholding Action Plan). "Save and next" keeps the answers on the phone (Back too); the last
 * checkpoint's "Submit requirement" decides the requirement (all Yes conforms, else a gap) into the same fields as before
 * (checkpointAnswers, conformance, gapsIdentified, comments, capturedEvidences) and returns to the checklist.
 * 2026-12-14 (the user): the progress reviews (milestones 2 and 3) no longer answer the checkpoints; they use
 * ReviewRequirementScreen.
 */
export function CheckpointFlowScreen() {
  const app = useSa();
  const { listed: listedMax, free: freeMax } = photoLimits(app.details);
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const capturer = useSaPhotoCapture();
  const { params } = useRoute<{ parameterIndex: number; requirementIndex: number }>();
  const module: ChecklistModule = 'baselineDiagnostic';
  const stage: CheckpointStage = 'baseline';
  const data = app.details ? moduleData(app, module) : null;
  const parameter = data?.parameters?.[params.parameterIndex] ?? null;
  const question = parameter?.requirements?.[params.requirementIndex] ?? null;
  const draftKey = parameter && question ? baselineDraftKey(parameter, params.parameterIndex, question, params.requirementIndex) : null;
  const options = useMemo(() => (question ? stageOptions(question, stage) : []), [question, stage]);
  const [answers, setAnswers] = useState<CheckpointAnswer[]>(() =>
    data && parameter && question ? shownAnswers(data, parameter, params.parameterIndex, question, params.requirementIndex, stage) : [],
  );
  const [step, setStep] = useState(() => {
    const first = answers.findIndex(a => !a.answer);
    return first >= 0 ? first : 0;
  });
  const [errors, setErrors] = useState<StepErrors>({});
  const [point, setPoint] = useState('');
  const present = usePresentPhotos(question?.capturedEvidences, app.photos, kept => {
    if (question) question.capturedEvidences = kept;
    app.update();
  });
  const [photos, setPhotos] = useState<ConsultantPhoto[]>([]);
  useEffect(() => {
    if (present) setPhotos(present as ConsultantPhoto[]);
  }, [present]);
  const busy = useRef(false);
  const leaving = useRef(false);

  // As the requirement pages (audit M1): the answers are kept half a second after each change, and at once when the screen
  // closes (Back keeps them); the photos are on the requirement already.
  const pending = useRef<CheckpointAnswer[] | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const firstRun = useRef(true);
  const keepDraft = useCallback(() => {
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
    if (!data || !draftKey || !pending.current) return;
    data.drafts = {
      ...(data.drafts ?? {}),
      [draftKey]: { ...(data.drafts?.[draftKey] ?? {}), answers: pending.current },
    };
    pending.current = null;
    app.update();
  }, [app, data, draftKey]);
  useEffect(() => {
    if (firstRun.current) {
      firstRun.current = false;
      return;
    }
    pending.current = answers;
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(keepDraft, 500);
  }, [answers, keepDraft]);
  useEffect(() => () => keepDraft(), [keepDraft]);

  useBackHandler(() => {
    nav.pop();
    return true;
  });

  if (!data || !parameter || !question || options.length === 0) {
    return (
      <Page>
        <HeroHeader title={parameter?.parameterName ?? ''} subtitle={app.zedId} onBack={() => nav.pop()} />
      </Page>
    );
  }

  const code = checklistCode(app.details, parameter, question, params.requirementIndex);
  const count = options.length;
  const option: Option = options[step]!;
  const answer = answers[step]!;
  const last = step === count - 1;

  const update = (change: (a: CheckpointAnswer) => CheckpointAnswer) => setAnswers(list => list.map((a, i) => (i === step ? change(a) : a)));
  const ownPhotos = (k: number, list: CheckpointAnswer[] = answers) => photos.filter(p => (list[k]?.photoIds ?? []).includes(p.photoId));
  const listedOf = (k: number) => options[k]!.checkpoint!.evidences ?? [];

  const pick = (value: string) => {
    setErrors(e => ({ ...e, answer: undefined }));
    // A Yes keeps no actions (as the server stores it); a Partial / No keeps the actions the server already has for it.
    update(a => ({ ...a, answer: value, actions: value === YES ? [] : a.actions }));
  };

  // ---- the evidence photos (on the requirement, as before; each checkpoint knows its own by id)
  const setPhotoList = (list: ConsultantPhoto[]) => {
    setPhotos(list);
    question.capturedEvidences = list;
    app.update();
  };
  /** A photo for a listed evidence (its name on the photo) or a free one; the camera, as the evidence field did. */
  const capture = async (label: string | null) => {
    if (busy.current) return;
    busy.current = true;
    try {
      const taken = await capturer.capture('camera');
      if (!taken) return;
      const photo: ConsultantPhoto = label != null ? { ...taken, name: label } : taken;
      setPhotoList([...photos, photo]);
      update(a => ({ ...a, photoIds: [...(a.photoIds ?? []), photo.photoId] }));
      setErrors(e => ({ ...e, evidence: undefined }));
    } finally {
      busy.current = false;
    }
  };
  const remove = (photo: ConsultantPhoto) =>
    ui.alert(
      null,
      t('cpflow.removePhotoConfirm'),
      [
        { text: t('common.no'), style: 'cancel' },
        {
          text: t('common.yes'),
          onPress: () => {
            setPhotoList(photos.filter(p => p.photoId !== photo.photoId));
            update(a => ({ ...a, photoIds: (a.photoIds ?? []).filter(id => id !== photo.photoId) }));
            void removePhoto(app.photos, photo);
          },
        },
      ],
      true,
    );

  // ---- the remarks as points (the meeting screens' points with voice typing)
  const points = remarkPoints(answer.remarks);
  const setRemarkText = (text: string | null) => update(a => ({ ...a, remarks: text }));
  const tooLong = (text: string) => {
    if (text.length <= REMARKS_MAX) return false;
    ui.toast(t('cpflow.error.remarksTooLong', { Max: REMARKS_MAX }));
    return true;
  };
  const addPoint = () => {
    const typed = point.trim();
    if (!typed) return;
    const next = bulletText([...points, typed]);
    if (tooLong(next)) return;
    setErrors(e => ({ ...e, remarks: undefined }));
    setRemarkText(next);
    setPoint('');
  };
  const remarks: ReturnType<typeof useBulletComment> = {
    comment: answer.remarks ?? '',
    setComment: v => setRemarkText(typeof v === 'function' ? v(answer.remarks ?? '') : v),
    point,
    setPoint,
    points,
    add: addPoint,
    remove: i => setRemarkText(bulletText(points.filter((_, j) => j !== i)) || null),
    final: () => answer.remarks ?? '',
    used: (answer.remarks ?? '').length,
    room: Math.max(0, REMARKS_MAX - (bulletText(points).length + (points.length ? 1 : 0) + 2)),
  };
  /** The answers with a point still being typed added to this checkpoint's remarks; null when too long. */
  const withTypedPoint = (): CheckpointAnswer[] | null => {
    const typed = point.trim();
    if (!typed) return answers;
    const next = bulletText([...points, typed]);
    if (tooLong(next)) return null;
    const list = answers.map((a, i) => (i === step ? { ...a, remarks: next } : a));
    setAnswers(list);
    setPoint('');
    return list;
  };

  /** The problems of one checkpoint: an answer; Yes: its evidence; remarks (every answer). */
  const problemsOf = (k: number, list: CheckpointAnswer[]): StepErrors => {
    const a = list[k]!;
    const out: StepErrors = {};
    if (!a.answer) out.answer = t('cpflow.error.answer');
    if (a.answer === YES) {
      const own = ownPhotos(k, list);
      const listed = listedOf(k);
      if (listed.length > 0) {
        const missing = missingEvidence(t, listed, own);
        if (missing) out.evidence = t('cpflow.error.evidence', { Evidence: missing });
      } else if (own.length === 0) out.evidence = t('cpflow.error.photo');
    }
    if (a.answer && remarkPoints(a.remarks).length === 0) out.remarks = t('cpflow.error.remarks');
    return out;
  };

  const saveNext = () => {
    const list = withTypedPoint();
    if (!list) return;
    const problems = problemsOf(step, list);
    setErrors(problems);
    if (Object.keys(problems).length > 0) return;
    pending.current = list;
    keepDraft();
    setStep(step + 1);
  };

  const submitRequirement = async () => {
    if (leaving.current || present == null) return;
    const list = withTypedPoint();
    if (!list) return;
    for (let k = 0; k < count; k++) {
      const problems = problemsOf(k, list);
      if (Object.keys(problems).length > 0) {
        setStep(k);
        setErrors(problems);
        return;
      }
    }
    // The photos of a checkpoint answered No are not sent (and are taken off the phone).
    const dropped = new Set(list.flatMap(a => (a.answer === NO ? (a.photoIds ?? []) : [])));
    const kept = photos.filter(p => !dropped.has(p.photoId));
    const final = list.map(a => (a.answer === NO ? { ...a, photoIds: null } : a));
    // The server's rules once more (the same wording as it answers).
    const problem = checkpointProblem(question, final, stage, kept.length > 0, t);
    if (problem) return ui.snackbar(problem);
    leaving.current = true;
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
    pending.current = null;
    if (data.drafts?.[draftKey!]) {
      const rest = { ...data.drafts };
      delete rest[draftKey!];
      data.drafts = rest;
    }
    question.checkpointAnswers = final;
    question.capturedEvidences = kept;
    question.reviewNeeded = false;
    for (const p of photos) if (dropped.has(p.photoId)) void removePhoto(app.photos, p);
    const comments = yesRemarks(final);
    question.conformance = conformanceOf(final);
    question.gapsIdentified = gapPoints(final).length > 0 ? gapPoints(final) : null;
    question.comments = comments && comments.length <= REQUIREMENT_REMARKS_MAX ? comments : null;
    // As before: the actions the server already has for a Partial / No join the requirement's action plan on the phone.
    const added = addActionsToPlan(moduleData(app, 'handholdingActionPlan', true), question, plannedFrom(final));
    if (added > 0) ui.toast(t(added === 1 ? 'requirement.actionsAdded.one' : 'requirement.actionsAdded.other', { Count: added }));
    onRequirementUpdated(parameter, module);
    await app.update();
    nav.pop();
  };

  const evidenceShown = answer.answer === YES || answer.answer === PARTIAL;
  const evidenceRequired = answer.answer === YES && !optionalOnly(listedOf(step));
  const gapAnswer = answer.answer === PARTIAL || answer.answer === NO;
  const listedHere = listedOf(step);
  const freeHere = ownPhotos(step);

  return (
    <Page testID="checkpoint-flow">
      <HeroHeader title={t('cpflow.header', { Parameter: parameter.parameterName ?? '', Code: code })} subtitle={t('cpflow.stepOf', { Number: step + 1, Total: count })} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled" testID={`checkpoint-${step}`}>
        <Card>
          <View style={z.rowBetween}>
            <Text style={styles.reqHead}>{t('cpflow.requirement', { Code: code })}</Text>
            <RequirementVideoButton url={question.videoUrl} code={code} />
          </View>
          {question.questionDescription?.trim() ? <Text style={styles.reqText}>{question.questionDescription.trim()}</Text> : null}
          <View style={styles.steps} testID="cp-steps">
            {answers.map((a, i) => (
              <View key={i} style={[styles.stepSeg, a.answer ? { backgroundColor: ANSWER_FILL[a.answer] } : null, i === step && styles.stepCurrent]} testID={`cp-step-${i}`} />
            ))}
          </View>
        </Card>

        <Card style={errors.answer || errors.evidence || errors.remarks ? styles.cardError : null} testID="cp-card">
          <Text style={styles.caps}>
            {t('cpflow.checkpoint', { Number: step + 1 })}
            <Text style={styles.star}> *</Text>
          </Text>
          <Text style={styles.cpText} testID="cp-text">
            {option.label ?? ''}
          </Text>
          <View style={styles.answers}>
            {[YES, PARTIAL, NO].map(v => {
              const on = answer.answer === v;
              return (
                <Pressable
                  key={v}
                  style={[styles.answer, on && { backgroundColor: ANSWER_FILL[v], borderColor: ANSWER_FILL[v] }]}
                  onPress={() => pick(v)}
                  accessibilityRole="radio"
                  accessibilityState={{ selected: on }}
                  testID={`cp-answer-${v.toLowerCase()}`}
                >
                  <Text style={[styles.answerText, on && { color: C.tInverse }]}>{t(ANSWER_LABEL[v]!)}</Text>
                </Pressable>
              );
            })}
          </View>
          {errors.answer ? <Text style={styles.error}>{errors.answer}</Text> : null}

          {evidenceShown ? (
            <View style={styles.section} testID="cp-evidence">
              <View style={styles.sectionHead}>
                <Text style={styles.caps}>
                  {t('cpflow.evidence')}
                  {evidenceRequired ? <Text style={styles.star}> *</Text> : null}
                </Text>
                <Text style={styles.sectionNote} testID="cp-evidence-note">
                  {evidenceRequired ? t('cpflow.evidenceRequired') : answer.answer === YES ? t('cpflow.ev.optional') : t('cpflow.evidenceOptional')}
                </Text>
              </View>
              {listedHere.length > 0 ? (
                listedHere.map((e, i) => {
                  const label = evidenceLabel(t, e, i);
                  const mine = freeHere.filter(p => p.name === label);
                  return (
                    <View key={`${i}-${label}`} style={[styles.evBlock, i > 0 && styles.evBlockDivider]} testID={`cp-ev-${i}`}>
                      <View style={styles.evRow}>
                        <Text style={styles.evName}>{label}</Text>
                        <EvidenceNeed evidence={e} listed={listedHere} testID={`cp-ev-${i}`} />
                        {mine.length < listedMax ? (
                          <CaptureButton label={t('cpflow.capture')} onPress={() => capture(label)} testID={`cp-ev-${i}-capture`} />
                        ) : null}
                      </View>
                      <PhotoStrip photos={mine} max={listedMax} onRemove={remove} testID={`cp-ev-${i}`} />
                    </View>
                  );
                })
              ) : (
                <View style={styles.evBlock} testID="cp-ev-free">
                  <View style={styles.evRow}>
                    <Text style={styles.evName}>{t('cpflow.freeEvidence', { Count: freeHere.length, Max: freeMax })}</Text>
                    {freeHere.length < freeMax ? <CaptureButton label={t('cpflow.capture')} onPress={() => capture(null)} testID="cp-ev-free-capture" /> : null}
                  </View>
                  <PhotoStrip photos={freeHere} max={freeMax} onRemove={remove} testID="cp-ev-free" />
                </View>
              )}
              {errors.evidence ? <Text style={styles.error}>{errors.evidence}</Text> : null}
            </View>
          ) : null}

          <View style={styles.section} testID="cp-remarks">
            <View style={styles.sectionHead}>
              <Text style={styles.caps} testID="cp-remarks-heading">
                {gapAnswer ? t('cpflow.gapIdentified') : t('cpflow.remarks')}
                <Text style={styles.star}> *</Text>
              </Text>
              <Text style={styles.sectionNote}>{`${(answer.remarks ?? '').length}/${REMARKS_MAX}`}</Text>
            </View>
            <View style={styles.remarksBox}>
              <BulletComments b={remarks} placeholder={gapAnswer ? t('cpflow.gapPlaceholder') : t('cpflow.remarksPlaceholder')} error={errors.remarks} testID="cp-remark" />
            </View>
            {gapAnswer ? (
              <View style={styles.hapNote} testID="cp-hap-note">
                <ZIcon name="info" size={14} color={C.warningText} />
                <Text style={styles.hapNoteText}>{t('cpflow.hapNote')}</Text>
              </View>
            ) : null}
          </View>
        </Card>

      </ZScroll>
      {/* Clear of the phone's navigation bar. */}
      {/* 2026-12-14 (the product owner): no requirement result summary above the buttons. */}
      <View style={[styles.footer, { paddingBottom: 14 + bottomInset }]}>
        <View style={styles.footerButtons}>
          <ZButton
            title={t('cpflow.previous')}
            variant="outline"
            disabled={step === 0}
            onPress={() => {
              setErrors({});
              setStep(step - 1);
            }}
            style={styles.flex}
            testID="cp-previous"
          />
          {last ? (
            <ZButton title={t('cpflow.submitRequirement')} onPress={submitRequirement} style={[styles.flex, styles.submitRequirement]} testID="cp-submit" />
          ) : (
            <ZButton title={t('cpflow.saveNext')} onPress={saveNext} style={styles.flex} testID="cp-save-next" />
          )}
        </View>
      </View>
    </Page>
  );
}

/** The chip colours of an earlier answer shown with a checkpoint (Yes conforms, Partial in progress, No a gap). */
const ANSWER_CHIP: Record<string, { bg: string; fg: string }> = { [YES]: CHIP.conforms, [PARTIAL]: CHIP.inProgress, [NO]: CHIP.gap };

/**
 * 2026-12-14 (the user): a progress review requirement on one screen, with the earlier sections to view and the remarks as points.
 * 2026-12-15 (the user, approved design: "save the highlighted section just below the checkpoint text ... the actionable items ...
 * the linked evidences ... In case of yes, consultant have to capture the same. In case of no or partial, it will be optional"):
 * each checkpoint not confirmed Yes before (reviewOptions) answers "Is proposed activity completed?" just below its text, marks
 * each actionable item (the actions the baseline ticked for it) Completed or Pending, and captures its linked evidences (else up
 * to five free photos). Yes needs every item Completed and every linked evidence captured; Partial / No: photos optional. The
 * requirement's answer follows (all Yes = Yes, all No = No, else Partial). "Submit requirement" keeps the checkpoint answers (the
 * completed items as their actions), the requirement's answer, remarks and photos and returns to the checklist; Back keeps the
 * entries on the phone. A requirement without checkpoints keeps the one "Is proposed activity completed" card.
 */
export function ReviewRequirementScreen() {
  const app = useSa();
  const { listed: listedMax, free: freeMax } = photoLimits(app.details);
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const capturer = useSaPhotoCapture();
  const { params } = useRoute<{ parameterIndex: number; requirementIndex: number }>();
  const milestoneStage = stageOf(app.details?.milestone);
  const stage = milestoneStage === 'review1' || milestoneStage === 'review2' ? milestoneStage : null;
  const data = app.details && stage ? moduleData(app, 'progressReview') : null;
  const parameter = data?.parameters?.[params.parameterIndex] ?? null;
  const question = parameter?.requirements?.[params.requirementIndex] ?? null;
  const draftKey = parameter && question ? baselineDraftKey(parameter, params.parameterIndex, question, params.requirementIndex) : null;
  const [draft] = useState(() => (data && draftKey ? data.drafts?.[draftKey] : undefined));
  const options = useMemo(() => (question && stage ? reviewOptions(question, stage) : []), [question, stage]);
  const [answers, setAnswers] = useState<CheckpointAnswer[]>(() => {
    if (!question || !stage) return [];
    const start = initialReviewAnswers(question, stage);
    const kept = draft?.answers;
    // 2026-12-21: each answer as its items stand (every item Completed: Yes; a Yes with an item not completed: cleared).
    return (kept ? start.map(a => kept.find(k => k.id === a.id) ?? a) : start).map((a, k) => (options[k]?.checkpoint ? autoReviewAnswer(options[k]!.checkpoint!, a) : a));
  });
  const [proposed, setProposed] = useState<string | null>(draft?.proposed !== undefined ? draft.proposed : (question?.isProposedActivityCompleted ?? null));
  const remarks = useBulletComment(REMARKS_MAX, draft?.remarks ?? question?.comments ?? '');
  const [errors, setErrors] = useState<Record<string, string | undefined>>({});
  const present = usePresentPhotos(question?.capturedEvidences, app.photos, kept => {
    if (question) question.capturedEvidences = kept;
    app.update();
  });
  const [photos, setPhotos] = useState<ConsultantPhoto[]>([]);
  useEffect(() => {
    if (present) setPhotos(present as ConsultantPhoto[]);
  }, [present]);
  const busy = useRef(false);
  const leaving = useRef(false);

  // As the requirement pages (audit M1): the entries are kept half a second after each change, and at once when the screen
  // closes (Back keeps them); the photos are on the requirement already.
  const pending = useRef<{ proposed: string | null; remarks: string; answers: CheckpointAnswer[] } | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const firstRun = useRef(true);
  const keepDraft = useCallback(() => {
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
    if (!data || !draftKey || !pending.current) return;
    data.drafts = { ...(data.drafts ?? {}), [draftKey]: { ...(data.drafts?.[draftKey] ?? {}), ...pending.current } };
    pending.current = null;
    app.update();
  }, [app, data, draftKey]);
  useEffect(() => {
    if (firstRun.current) {
      firstRun.current = false;
      return;
    }
    if (leaving.current) return;
    pending.current = { proposed, remarks: remarks.comment, answers };
    if (timer.current) clearTimeout(timer.current);
    timer.current = setTimeout(keepDraft, 500);
  }, [proposed, remarks.comment, answers, keepDraft]);
  useEffect(() => () => keepDraft(), [keepDraft]);

  useBackHandler(() => {
    nav.pop();
    return true;
  });

  if (!data || !stage || !parameter || !question) {
    return (
      <Page>
        <HeroHeader title={parameter?.parameterName ?? ''} subtitle={app.zedId} onBack={() => nav.pop()} />
      </Page>
    );
  }

  const code = checklistCode(app.details, parameter, question, params.requirementIndex);
  const perCheckpoint = options.length > 0;
  const clearError = (...keys: string[]) => setErrors(e => ({ ...e, ...Object.fromEntries(keys.map(k => [k, undefined])) }));
  const update = (k: number, change: (a: CheckpointAnswer) => CheckpointAnswer) => setAnswers(list => list.map((a, i) => (i === k ? change(a) : a)));
  const ownPhotos = (k: number, list: CheckpointAnswer[] = answers) => photos.filter(p => (list[k]?.photoIds ?? []).includes(p.photoId));
  const owned = new Set(answers.flatMap(a => a.photoIds ?? []));
  /** Photos of the requirement no checkpoint holds (taken before 2026-12-15, or a requirement without checkpoints). */
  const loose = photos.filter(p => !owned.has(p.photoId));

  const setPhotoList = (list: ConsultantPhoto[]) => {
    setPhotos(list);
    question.capturedEvidences = list;
    app.update();
  };
  /** A photo for checkpoint k (null: the requirement's own photos), named for a linked evidence or free; the camera. */
  const capture = async (k: number | null, label: string | null) => {
    if (busy.current) return;
    busy.current = true;
    try {
      const taken = await capturer.capture('camera');
      if (!taken) return;
      const photo: ConsultantPhoto = label != null ? { ...taken, name: label } : taken;
      setPhotoList([...photos, photo]);
      if (k != null) update(k, a => ({ ...a, photoIds: [...(a.photoIds ?? []), photo.photoId] }));
      clearError(k != null ? `${k}.evidence` : 'evidence');
    } finally {
      busy.current = false;
    }
  };
  const remove = (photo: ConsultantPhoto) =>
    ui.alert(
      null,
      t('cpflow.removePhotoConfirm'),
      [
        { text: t('common.no'), style: 'cancel' },
        {
          text: t('common.yes'),
          onPress: () => {
            setPhotoList(photos.filter(p => p.photoId !== photo.photoId));
            setAnswers(list => list.map(a => (a.photoIds?.includes(photo.photoId) ? { ...a, photoIds: a.photoIds.filter(id => id !== photo.photoId) } : a)));
            void removePhoto(app.photos, photo);
          },
        },
      ],
      true,
    );

  /** 2026-12-21: only an answer the items allow (reviewChoices); the others are disabled. */
  const pick = (k: number, value: string) => {
    if (!reviewChoices(options[k]!.checkpoint!, answers[k]!).includes(value)) return;
    update(k, a => ({ ...a, answer: value }));
    clearError(`${k}.answer`, `${k}.items`, `${k}.evidence`);
  };
  /** An actionable item marked Completed (done) or Pending; every item Completed makes the answer Yes, a Pending one clears a Yes. */
  const mark = (k: number, item: string, done: boolean) => {
    update(k, a => markReviewItem(options[k]!.checkpoint!, a, item, done));
    clearError(`${k}.answer`, `${k}.items`);
  };

  /** The problems of checkpoint k: its answer, every item marked (all Completed for Yes), Yes: its evidence. */
  const problemsOf = (k: number, list: CheckpointAnswer[]): Record<string, string> => {
    const a = list[k]!;
    const c = options[k]!.checkpoint!;
    const out: Record<string, string> = {};
    if (!a.answer) out[`${k}.answer`] = t('cpflow.error.answer');
    const items = actionItems(c);
    if (items.some(i => !a.actions.includes(i) && !(a.pending ?? []).includes(i))) out[`${k}.items`] = t('cpflow.error.items');
    else if (a.answer === YES && items.some(i => !a.actions.includes(i))) out[`${k}.items`] = t('cpflow.error.itemsYes');
    if (a.answer === YES) {
      const own = ownPhotos(k, list);
      const listed = c.evidences ?? [];
      if (listed.length > 0) {
        const missing = missingEvidence(t, listed, own);
        if (missing) out[`${k}.evidence`] = t('cpflow.error.evidence', { Evidence: missing });
      } else if (own.length === 0) out[`${k}.evidence`] = t('cpflow.error.photo');
    }
    return out;
  };

  const submitRequirement = async () => {
    if (leaving.current || present == null) return;
    const comment = remarks.final();
    if (comment == null) return;
    let problems: Record<string, string> = {};
    if (perCheckpoint) {
      answers.forEach((_, k) => (problems = { ...problems, ...problemsOf(k, answers) }));
    } else if (!proposed) problems.proposed = t('cpflow.error.proposed');
    else if (proposed === YES && photos.length === 0 && !question.evidenceOptional) problems.evidence = t('cpflow.error.proposedPhoto');
    if (remarkPoints(comment).length === 0) problems.remarks = t('cpflow.error.remarks');
    setErrors(problems);
    if (Object.keys(problems).length > 0) {
      ui.toast(Object.values(problems)[0]!);
      return;
    }
    leaving.current = true;
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
    pending.current = null;
    if (data.drafts?.[draftKey!]) {
      const rest = { ...data.drafts };
      delete rest[draftKey!];
      data.drafts = rest;
    }
    // The checkpoint answers (the completed items as their actions), the requirement's answer from them, remarks and photos.
    question.checkpointAnswers = perCheckpoint ? answers.map(a => ({ ...a, remarks: null })) : null;
    question.isProposedActivityCompleted = perCheckpoint ? proposedOf(answers) : proposed;
    question.comments = comment;
    question.capturedEvidences = photos;
    question.reviewNeeded = false;
    onRequirementUpdated(parameter, 'progressReview');
    await app.update();
    nav.pop();
  };

  /** An earlier answer of a checkpoint as a chip ("Baseline: Partial"), or nothing. */
  const earlierChip = (key: string, value: string | null | undefined, testID: string) =>
    value && ANSWER_CHIP[value] ? (
      <View style={[styles.chip, { backgroundColor: ANSWER_CHIP[value]!.bg }]}>
        <Text style={[styles.chipText, { color: ANSWER_CHIP[value]!.fg }]} testID={testID}>
          {t(key, { Answer: answerLabel(t, value) })}
        </Text>
      </View>
    ) : null;

  /** Yes / Partial / No buttons; those not in allowed are disabled. */
  const answerButtons = (value: string | null, onPick: (v: string) => void, testID: string, allowed: readonly string[] = [YES, PARTIAL, NO]) => (
    <View style={styles.answers}>
      {[YES, PARTIAL, NO].map(v => {
        const on = value === v;
        const off = !allowed.includes(v);
        return (
          <Pressable
            key={v}
            style={[styles.answer, on && { backgroundColor: ANSWER_FILL[v], borderColor: ANSWER_FILL[v] }, off && styles.answerOff]}
            onPress={() => onPick(v)}
            disabled={off}
            accessibilityRole="radio"
            accessibilityState={off ? { selected: on, disabled: true } : { selected: on }}
            testID={`${testID}-${v.toLowerCase()}`}
          >
            <Text style={[styles.answerText, on && { color: C.tInverse }, off && styles.answerTextOff]}>{t(ANSWER_LABEL[v]!)}</Text>
          </Pressable>
        );
      })}
    </View>
  );

  const yesCount = answers.filter(a => a.answer === YES).length;
  const pendingCount = answers.reduce((n, a, k) => n + actionItems(options[k]!.checkpoint!).filter(i => !a.actions.includes(i)).length, 0);

  return (
    <Page testID="review-requirement">
      <HeroHeader
        title={t('cpflow.header', { Parameter: parameter.parameterName ?? '', Code: code })}
        subtitle={t('cpflow.reviewSubtitle', { Number: stage === 'review1' ? 1 : 2 })}
        onBack={() => nav.pop()}
      />
      <ZScroll contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
        <Card>
          <View style={z.rowBetween}>
            <Text style={styles.reqHead}>{t('cpflow.requirement', { Code: code })}</Text>
            <RequirementVideoButton url={question.videoUrl} code={code} />
          </View>
          {question.questionDescription?.trim() ? <Text style={styles.reqText}>{question.questionDescription.trim()}</Text> : null}
          {/* The earlier sections of this requirement, read-only (as on its page). */}
          <View style={styles.earlier} testID="cp-earlier">
            <Text style={styles.caps}>{t('review.earlierSections')}</Text>
            {REVIEW_ROWS.map(m => (
              <View key={m} style={styles.earlierRow} testID={`review-${m}`}>
                <Text style={styles.earlierLabel}>{moduleTitle(t, m)}</Text>
                <ZButton
                  title={t('review.view')}
                  small
                  variant="outline"
                  onPress={() => nav.push('RequirementReview', { module: 'progressReview', parameterIndex: params.parameterIndex, requirementIndex: params.requirementIndex, review: m })}
                  testID={`review-${m}-view`}
                />
              </View>
            ))}
          </View>
        </Card>

        {perCheckpoint ? <Text style={[styles.caps, styles.rvCount]}>{t('cpflow.reviewCheckpoints', { Count: options.length })}</Text> : null}
        {options.map((o, k) => {
          const c = o.checkpoint!;
          const a = answers[k]!;
          const items = actionItems(c);
          const listed = c.evidences ?? [];
          const own = ownPhotos(k);
          const failed = errors[`${k}.answer`] || errors[`${k}.items`] || errors[`${k}.evidence`];
          return (
            <Card key={`${c.id}-${k}`} style={[styles.proposedCard, failed ? styles.cardError : null]} testID={`rv-checkpoint-${k}`}>
              <View style={styles.rvCheckpoint}>
                <Text style={styles.rvNumber}>{`${k + 1}.`}</Text>
                <View style={styles.flex}>
                  <Text style={styles.rvText} testID={`rv-checkpoint-${k}-text`}>
                    {o.label ?? ''}
                  </Text>
                  <View style={styles.rvChips}>
                    {earlierChip('cpflow.baselineAnswer', c.baselineAnswer, `rv-checkpoint-${k}-baseline`)}
                    {stage === 'review2' ? earlierChip('cpflow.review1Answer', c.review1Answer, `rv-checkpoint-${k}-review1`) : null}
                  </View>
                </View>
              </View>

              <View style={styles.rvQuestion} testID={`rv-checkpoint-${k}-proposed`}>
                <Text style={styles.caps}>
                  {t('cpflow.proposed')}
                  <Text style={styles.star}> *</Text>
                </Text>
                {answerButtons(a.answer, v => pick(k, v), `rv-checkpoint-${k}-answer`, reviewChoices(c, a))}
                {ITEMS_NOTE[itemsState(c, a)] ? (
                  <Text style={styles.answerNote} testID={`rv-checkpoint-${k}-answer-note`}>
                    {t(ITEMS_NOTE[itemsState(c, a)]!)}
                  </Text>
                ) : null}
                {errors[`${k}.answer`] ? <Text style={styles.error}>{errors[`${k}.answer`]}</Text> : null}
              </View>

              <View style={styles.section} testID={`rv-checkpoint-${k}-items`}>
                <Text style={styles.caps}>
                  {t('cpflow.items')}
                  {items.length > 0 ? <Text style={styles.star}> *</Text> : null}
                </Text>
                {items.length === 0 ? <Text style={styles.sectionNote}>{t('cpflow.noItems')}</Text> : null}
                {items.map((item, i) => {
                  const done = a.actions.includes(item);
                  const left = (a.pending ?? []).includes(item);
                  return (
                    <View key={`${i}-${item}`} style={[styles.itemRow, i > 0 && styles.evBlockDivider]} testID={`rv-checkpoint-${k}-item-${i}`}>
                      <Text style={styles.itemText}>{item}</Text>
                      <View style={styles.itemToggle}>
                        <Pressable
                          style={[styles.itemOpt, done && styles.itemDone]}
                          onPress={() => mark(k, item, true)}
                          accessibilityRole="radio"
                          accessibilityState={{ selected: done }}
                          testID={`rv-checkpoint-${k}-item-${i}-done`}
                        >
                          <Text style={[styles.itemOptText, done && { color: C.tInverse }]}>{t('cpflow.itemDone')}</Text>
                        </Pressable>
                        <Pressable
                          style={[styles.itemOpt, left && styles.itemPending]}
                          onPress={() => mark(k, item, false)}
                          accessibilityRole="radio"
                          accessibilityState={{ selected: left }}
                          testID={`rv-checkpoint-${k}-item-${i}-pending`}
                        >
                          <Text style={[styles.itemOptText, left && { color: C.tInverse }]}>{t('cpflow.itemPending')}</Text>
                        </Pressable>
                      </View>
                    </View>
                  );
                })}
                {errors[`${k}.items`] ? <Text style={styles.error}>{errors[`${k}.items`]}</Text> : null}
              </View>

              <View style={styles.section} testID={`rv-checkpoint-${k}-evidence`}>
                <View style={styles.sectionHead}>
                  <Text style={styles.caps}>
                    {listed.length > 0 ? t('cpflow.linkedEvidences') : t('cpflow.evidence')}
                    {a.answer === YES && !optionalOnly(listed) ? <Text style={styles.star}> *</Text> : null}
                  </Text>
                  <Text style={styles.sectionNote}>{optionalOnly(listed) ? t('cpflow.ev.optional') : a.answer === YES ? t('cpflow.evidenceRequired') : t('cpflow.evidenceReview')}</Text>
                </View>
                {listed.length > 0 ? (
                  listed.map((e, i) => {
                    const label = evidenceLabel(t, e, i);
                    const mine = own.filter(p => p.name === label);
                    return (
                      <View key={`${i}-${label}`} style={[styles.evBlock, i > 0 && styles.evBlockDivider]} testID={`rv-checkpoint-${k}-ev-${i}`}>
                        <View style={styles.evRow}>
                          <Text style={styles.evName}>{label}</Text>
                          <EvidenceNeed evidence={e} listed={listed} testID={`rv-checkpoint-${k}-ev-${i}`} />
                          {mine.length < listedMax ? (
                            <CaptureButton label={t('cpflow.capture')} onPress={() => capture(k, label)} testID={`rv-checkpoint-${k}-ev-${i}-capture`} />
                          ) : null}
                        </View>
                        <PhotoStrip photos={mine} max={listedMax} onRemove={remove} testID={`rv-checkpoint-${k}-ev-${i}`} />
                      </View>
                    );
                  })
                ) : (
                  <View style={styles.evBlock} testID={`rv-checkpoint-${k}-ev-free`}>
                    <View style={styles.evRow}>
                      <Text style={styles.evName}>{t('cpflow.freeEvidence', { Count: own.length, Max: freeMax })}</Text>
                      {own.length < freeMax ? (
                        <CaptureButton label={t('cpflow.capture')} onPress={() => capture(k, null)} testID={`rv-checkpoint-${k}-ev-free-capture`} />
                      ) : null}
                    </View>
                    <PhotoStrip photos={own} max={freeMax} onRemove={remove} testID={`rv-checkpoint-${k}-ev-free`} />
                  </View>
                )}
                {errors[`${k}.evidence`] ? <Text style={styles.error}>{errors[`${k}.evidence`]}</Text> : null}
              </View>
            </Card>
          );
        })}

        <Card style={[styles.proposedCard, errors.evidence || errors.remarks ? styles.cardError : null]} testID="rv-card">
          {/* A requirement without checkpoints: its photos here; with checkpoints, only photos no checkpoint holds (to remove). */}
          {!perCheckpoint || loose.length > 0 ? (
            <View testID="cp-evidence">
              <View style={styles.sectionHead}>
                <Text style={styles.caps}>
                  {perCheckpoint ? t('cpflow.otherPhotos') : t('cpflow.evidence')}
                  {!perCheckpoint && proposed === YES && !question.evidenceOptional ? <Text style={styles.star}> *</Text> : null}
                </Text>
                {!perCheckpoint ? (
                  <Text style={styles.sectionNote} testID="cp-evidence-note">
                    {question.evidenceOptional ? t('cpflow.ev.optional') : t('cpflow.evidenceReview')}
                  </Text>
                ) : null}
              </View>
              <View style={styles.evBlock} testID="cp-ev-free">
                {!perCheckpoint ? (
                  <View style={styles.evRow}>
                    <Text style={styles.evName}>{t('cpflow.freeEvidence', { Count: photos.length, Max: freeMax })}</Text>
                    {photos.length < freeMax ? <CaptureButton label={t('cpflow.capture')} onPress={() => capture(null, null)} testID="cp-ev-free-capture" /> : null}
                  </View>
                ) : null}
                <PhotoStrip photos={perCheckpoint ? loose : photos} max={perCheckpoint ? loose.length : freeMax} onRemove={remove} testID="cp-ev-free" />
              </View>
              {errors.evidence ? <Text style={styles.error}>{errors.evidence}</Text> : null}
            </View>
          ) : null}

          <View style={!perCheckpoint || loose.length > 0 ? styles.section : null} testID="cp-remarks">
            <View style={styles.sectionHead}>
              <Text style={styles.caps} testID="cp-remarks-heading">
                {t('cpflow.remarks')}
                <Text style={styles.star}> *</Text>
              </Text>
              <Text style={styles.sectionNote}>{`${remarks.used}/${REMARKS_MAX}`}</Text>
            </View>
            <View style={styles.remarksBox}>
              <BulletComments
                b={{
                  ...remarks,
                  add: () => {
                    remarks.add();
                    clearError('remarks');
                  },
                }}
                placeholder={t('cpflow.remarksPlaceholder')}
                error={errors.remarks}
                testID="cp-remark"
              />
            </View>
          </View>
        </Card>

        {!perCheckpoint ? (
          <Card style={[styles.proposedCard, errors.proposed ? styles.cardError : null]} testID="cp-proposed">
            <Text style={styles.caps}>
              {t('cpflow.proposed')}
              <Text style={styles.star}> *</Text>
            </Text>
            {answerButtons(proposed, v => {
              setProposed(v);
              clearError('proposed', 'evidence');
            }, 'cp-proposed')}
            <Text style={styles.sectionNote}>{t('cpflow.proposedNote')}</Text>
            {errors.proposed ? <Text style={styles.error}>{errors.proposed}</Text> : null}
          </Card>
        ) : null}
      </ZScroll>
      {/* Clear of the phone's navigation bar. */}
      <View style={[styles.footer, { paddingBottom: 14 + bottomInset }]}>
        {perCheckpoint ? (
          <Text style={styles.rvSummary} testID="rv-summary">
            {t('cpflow.reviewSummary', { Yes: yesCount, Total: options.length, Pending: pendingCount })}
          </Text>
        ) : null}
        <View style={styles.footerButtons}>
          <ZButton title={t('common.back')} variant="outline" onPress={() => nav.pop()} style={styles.flex} testID="cp-back" />
          <ZButton title={t('cpflow.submitRequirement')} onPress={submitRequirement} style={[styles.flex, styles.submitRequirement]} testID="cp-submit" />
        </View>
      </View>
    </Page>
  );
}

function CaptureButton({ label, onPress, testID }: { label: string; onPress: () => void; testID: string }) {
  return (
    <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <ZIcon name="camera" size={14} color={C.tInverse} />
      <Text style={styles.captureText}>{label}</Text>
    </Pressable>
  );
}

/** Rule 63: "Mandatory" or "Optional" beside an evidence, where some of the listed ones are optional. */
function EvidenceNeed({ evidence: e, listed, testID }: { evidence: CheckpointEvidence; listed: readonly CheckpointEvidence[]; testID: string }) {
  const t = useT();
  if (!listed.some(x => x.optional)) return null;
  return (
    <View style={[styles.chip, { backgroundColor: e.optional ? C.muted : C.dangerBg }]} testID={`${testID}-${e.optional ? 'optional' : 'mandatory'}`}>
      <Text style={[styles.chipText, { color: e.optional ? C.tSecondary : C.dangerText }]}>{t(e.optional ? 'cpflow.ev.optional' : 'cpflow.ev.mandatory')}</Text>
    </View>
  );
}

/** As ZED SA: the photos taken, each with × (tap to view). */
function PhotoStrip({ photos, max, onRemove, testID }: { photos: ConsultantPhoto[]; max: number; onRemove: (p: ConsultantPhoto) => void; testID: string }) {
  const t = useT();
  if (photos.length === 0) return null;
  return (
    <View style={styles.strip} testID={`${testID}-photos`}>
      {photos.map((p, i) => (
        <Pressable key={p.photoId} style={styles.thumb} onPress={() => viewPhoto(p)} testID={`${testID}-photo-${i}`}>
          {p.photoPath ? <Image source={{ uri: fileUri(p.photoPath) }} style={StyleSheet.absoluteFill} resizeMode="cover" /> : <ZIcon name="image" size={20} color={C.tMuted} />}
          <Pressable style={styles.thumbRemove} onPress={() => onRemove(p)} hitSlop={8} accessibilityRole="button" accessibilityLabel={t('cpflow.removePhoto')} testID={`${testID}-photo-${i}-remove`}>
            <ZIcon name="close" size={12} color={C.tInverse} />
          </Pressable>
        </Pressable>
      ))}
      <Text style={styles.stripCount}>{`${photos.length}/${max}`}</Text>
    </View>
  );
}

/**
 * 2026-12-21: a progress review checkpoint's line under its answer: why some answers are disabled, by its actionable items'
 * state (checkpoints.ts itemsState / reviewChoices). None without items.
 */
const ITEMS_NOTE: Readonly<Partial<Record<string, string>>> = {
  allCompleted: 'cpflow.itemsAllDone',
  anyPending: 'cpflow.itemsPendingNotYes',
  unmarked: 'cpflow.itemsMarkForYes',
};

const styles = StyleSheet.create({
  flex: { flex: 1 },
  // checklist
  pageContent: { padding: 16, paddingBottom: 32 },
  summaryHead: { flexDirection: 'row', alignItems: 'center', gap: 16 },
  summaryOf: { fontSize: 15, fontWeight: '800', color: C.tPrimary },
  boxes: { flexDirection: 'row', gap: 8, marginTop: 16 },
  box: { flex: 1, borderRadius: 12, borderWidth: 1, borderColor: C.divider, backgroundColor: C.surface, paddingVertical: 10, paddingHorizontal: 4, alignItems: 'center' },
  boxValue: { fontSize: 20, fontWeight: '800' },
  boxLabel: { fontSize: 11, fontWeight: '700', marginTop: 2, textAlign: 'center', color: C.tSecondary },
  cpLine: { fontSize: 12, fontWeight: '500', color: C.tMuted, marginTop: 4 },
  infoNote: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.primaryBg, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, marginVertical: 14 },
  noteText: { flex: 1, fontSize: 12, fontWeight: '600', color: C.primaryDark },
  paramCard: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.divider, overflow: 'hidden', marginBottom: 10, elevation: 1 },
  band: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingHorizontal: 12, paddingVertical: 12, backgroundColor: C.surface },
  bandOpen: { borderBottomWidth: 1, borderBottomColor: C.divider },
  numBox: { minWidth: 32, height: 32, paddingHorizontal: 4, borderRadius: 9, alignItems: 'center', justifyContent: 'center' },
  numText: { fontSize: 13, fontWeight: '800' },
  paramName: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  paramProgressRow: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 7 },
  paramTrack: { flex: 1 },
  paramDone: { fontSize: 11, fontWeight: '700', color: C.tSecondary },
  paramChips: { alignItems: 'flex-end', gap: 4, flexShrink: 1 },
  chip: { borderRadius: 11, paddingHorizontal: 8, paddingVertical: 3 },
  chipText: { fontSize: 11, fontWeight: '800' },
  reqRow: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.surface, borderBottomWidth: 1, borderBottomColor: C.divider, paddingLeft: 14, paddingRight: 10, paddingVertical: 12 },
  reqRowLast: { borderBottomWidth: 0 },
  clause: { fontSize: 12, fontWeight: '800', color: C.primaryDark, letterSpacing: 0.3 },
  reqTitle: { fontSize: 13, fontWeight: '500', color: C.tPrimary, marginTop: 3, lineHeight: 19 },
  reqMeta: { fontSize: 11, fontWeight: '500', color: C.tMuted, marginTop: 4 },
  reqVideo: { marginLeft: 0, marginRight: 8 },
  submit: { minHeight: 52, borderRadius: 12, marginTop: 8 },
  grey: { backgroundColor: C.muted, borderColor: C.muted },
  // checkpoint flow
  content: { padding: 16, paddingBottom: 24 },
  reqHead: { flex: 1, fontSize: 13, fontWeight: '800', color: C.primaryDark },
  reqText: { fontSize: 14, fontWeight: '600', color: C.tPrimary, marginTop: 6, lineHeight: 20 },
  steps: { flexDirection: 'row', gap: 4, marginTop: 12 },
  stepSeg: { flex: 1, height: 6, borderRadius: 3, backgroundColor: C.muted },
  stepCurrent: { borderWidth: 1.5, borderColor: C.primary, height: 8, marginTop: -1 },
  cardError: { borderColor: C.danger, borderWidth: 1 },
  caps: { fontSize: 12, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.5 },
  star: { color: C.danger },
  cpText: { fontSize: 15, fontWeight: '600', color: C.tPrimary, marginTop: 6, lineHeight: 21 },
  answers: { flexDirection: 'row', gap: 8, marginTop: 12 },
  answer: { flex: 1, minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  answerText: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  // 2026-12-21: an answer the actionable items do not allow.
  answerOff: { backgroundColor: C.muted, borderColor: C.muted },
  answerTextOff: { color: C.tMuted },
  answerNote: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginTop: 6, lineHeight: 17 },
  error: { fontSize: 12, fontWeight: '600', color: C.danger, marginTop: 6 },
  section: { marginTop: 16, paddingTop: 14, borderTopWidth: 1, borderTopColor: C.divider },
  sectionHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 6 },
  sectionNote: { fontSize: 11, fontWeight: '500', color: C.tMuted },
  evBlock: { paddingVertical: 10 },
  evBlockDivider: { borderTopWidth: 1, borderTopColor: C.divider },
  evRow: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', gap: 8 },
  evName: { flex: 1, minWidth: 120, fontSize: 13, fontWeight: '600', color: C.tPrimary },
  captureButton: { flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 34, paddingHorizontal: 14, borderRadius: 10, backgroundColor: C.primaryDark },
  captureText: { fontSize: 13, fontWeight: '700', color: C.tInverse },
  strip: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 8, marginTop: 10 },
  thumb: { width: 64, height: 64, borderRadius: 10, overflow: 'hidden', backgroundColor: C.divider, alignItems: 'center', justifyContent: 'center' },
  thumbRemove: { position: 'absolute', top: 3, right: 3, width: 22, height: 22, borderRadius: 11, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center' },
  stripCount: { fontSize: 11, color: C.tMuted },
  remarksBox: { marginTop: 8 },
  hapNote: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, backgroundColor: C.warningBg, borderRadius: 10, paddingHorizontal: 10, paddingVertical: 8 },
  hapNoteText: { flex: 1, fontSize: 12, fontWeight: '600', color: C.warningText, lineHeight: 17 },
  footer: { backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingTop: 10, paddingBottom: 14 },
  footerButtons: { flexDirection: 'row', gap: 10 },
  submitRequirement: { backgroundColor: C.success, borderColor: C.success },
  earlier: { marginTop: 14, paddingTop: 12, borderTopWidth: 1, borderTopColor: C.divider, gap: 8 },
  earlierRow: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  earlierLabel: { flex: 1, fontSize: 13, fontWeight: '600', color: C.tPrimary },
  proposedCard: { marginTop: 12 },
  rvCheckpoint: { flexDirection: 'row', alignItems: 'flex-start', gap: 8, paddingVertical: 10 },
  rvNumber: { fontSize: 14, fontWeight: '800', color: C.primaryDark, lineHeight: 20 },
  rvText: { fontSize: 14, fontWeight: '600', color: C.tPrimary, lineHeight: 20 },
  rvChips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6, marginTop: 6 },
  // 2026-12-15 (approved design): each checkpoint's answer, actionable items and linked evidences.
  rvCount: { marginTop: 14 },
  rvQuestion: { marginTop: 6 },
  itemRow: { paddingVertical: 10, gap: 8 },
  itemText: { fontSize: 13, fontWeight: '600', color: C.tPrimary, lineHeight: 19 },
  itemToggle: { flexDirection: 'row', gap: 8 },
  itemOpt: { flex: 1, minHeight: 36, borderRadius: 9, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  itemDone: { backgroundColor: C.success, borderColor: C.success },
  itemPending: { backgroundColor: C.warning, borderColor: C.warning },
  itemOptText: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  rvSummary: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginBottom: 8 },
});
