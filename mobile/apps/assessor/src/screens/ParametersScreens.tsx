import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { useBackHandler, useNavigation, useRoute, useUi, VoiceInputButton, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { isAttendanceTakenToday, isLoggedOutToday } from '../attendance';
import { adoptServerAnswers, bulletsOf, bulletText, checksForRequest, initialChecks, listedOf, listedProblem, optionalOnly, photoLimits, serverDecided, type EvidenceCheck } from '../listedEvidence';
import {
  areAllParametersCompletedOrSubmitted,
  COMPLETED,
  EVIDENCE_ADDED,
  IN_PROGRESS,
  NO,
  SUBMITTED,
  YES,
  parameterNo,
  type AllottedParameters,
  type CheckpointAnswer,
  type ListedEvidence,
  type PhotoInformation,
  type RequirementDetails,
} from '../models';
import { RequirementVideoButton, requirementVideoUrl } from '../components/RequirementVideoButton';
import { Badge, C, Card, CharCounter, ConformanceChoice, EmptyState, Field, HeroHeader, Page, ProgressBar, ProgressRing, SectionLabel, Strip, z, ZButton, ZIcon, ZScroll, useBottomInset } from '../ui/zed';
import {
  ANSWERS,
  PARTIAL,
  checkpointCounts,
  checkpointOptions,
  capturedEvidence,
  checkpointProblem,
  conformanceOf,
  hasCheckpoints,
  parameterState,
  requirementCode,
  requirementState,
  type RequirementState,
  initialAnswers,
  setAnswer,
  setRemarks,
  toggleAction,
} from '../checkpoints';

const NEXT_BUTTON = 1;
const PREVIOUS_BUTTON = 2;
const BACK_BUTTON = 3;
const REVIEW_BUTTON = 4;

const requirementsOf = (p: AllottedParameters | null | undefined) => (p?.requirements ?? []).filter((q): q is RequirementDetails => !!q);

/**
 * 2026-12-02: the checklist's colours and labels of a requirement / parameter state (text keys).
 * 2026-12-07 (approved colours, as the consultant app): white cards; the number badge, the chip and the count in the
 * state's colour (2026-12-08, the user: no coloured side or top lines); Pending the light app colour instead of grey. In this app In progress is blue,
 * because amber is too close to the app's own orange (Pending).
 */
const STATE: Record<RequirementState, { value: string; label: string }> = {
  conforms: { value: C.success, label: 'checklist.conforms' },
  inProgress: { value: C.info, label: 'checklist.inProgress' },
  nc: { value: C.danger, label: 'checklist.nc' },
  pending: { value: C.primaryText, label: 'checklist.pending' },
};
const CHIP: Record<RequirementState, { bg: string; fg: string }> = {
  conforms: { bg: C.successBg, fg: C.successText },
  inProgress: { bg: C.infoBg, fg: C.infoText },
  nc: { bg: C.dangerBg, fg: C.dangerText },
  pending: { bg: C.primaryBg, fg: C.primaryText },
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
 * 2026-12-02 (approved redesign): the Assessment checklist. A summary (the share of requirements decided, Conforms / In progress /
 * NC / Pending, checkpoints answered), then one card per parameter coloured by its state, with its requirements; a requirement
 * opens its checkpoints one per screen (CheckpointFlow; a requirement without checkpoints keeps its page). Submit as before.
 */
export function ParametersPagerScreen() {
  const bottomInset = useBottomInset(); // 2026-12-04: clear of the phone's navigation bar.
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const [, setTick] = useState(0);
  const d = app.details;
  const all = (d?.allottedParameters ?? []).filter((p): p is AllottedParameters => !!p);
  const stateOfParameter = (p: AllottedParameters) => parameterState(requirementsOf(p).map(requirementState));
  // The first parameter not finished starts open.
  const [open, setOpen] = useState<Set<number>>(() => {
    const first = all.findIndex(p => requirementsOf(p).some(q => requirementState(q) === 'pending' || requirementState(q) === 'inProgress'));
    return new Set([first >= 0 ? first : 0]);
  });
  const requirements = all.flatMap(requirementsOf);
  const states = requirements.map(requirementState);
  const counts = { conforms: 0, inProgress: 0, nc: 0, pending: 0 } as Record<RequirementState, number>;
  states.forEach(s => (counts[s] += 1));
  const decided = counts.conforms + counts.nc;
  const cps = requirements.map(checkpointCounts).reduce((a, c) => ({ answered: a.answered + c.answered, total: a.total + c.total }), { answered: 0, total: 0 });
  // 2026-12-04: a parameter whose requirements are all decided is complete, whatever status an earlier draft left it with.
  // A requirement answered on the server before and not touched here (another phone, Clear data) counts as decided too.
  const decidedParameter = (p: AllottedParameters) =>
    requirementsOf(p).length > 0 &&
    requirementsOf(p).every(q => serverDecided(q) || ((requirementState(q) === 'conforms' || requirementState(q) === 'nc') && !!q.conformance && !q.reviewNeeded));
  const canSubmit = !!d && all.length > 0 && (areAllParametersCompletedOrSubmitted(d) || all.every(p => p.status === SUBMITTED || p.status === COMPLETED || decidedParameter(p)));
  const share = requirements.length ? decided / requirements.length : 0;

  const refreshed = () => {
    app.update();
    setTick(x => x + 1);
  };

  const openRequirement = (p: AllottedParameters, q: RequirementDetails, index: number) => {
    const go = () =>
      hasCheckpoints(q)
        ? nav.push('CheckpointFlow', { parameterId: p.parameterId, requirementId: q.id, onResult: refreshed })
        : nav.push('QuestionsPager', { parameterId: p.parameterId, parameterName: p.parameterName, start: index, onResult: refreshed });
    if (p.status === SUBMITTED) {
      ui.alert(
        t('parameters.submittedAlert.title'),
        t('parameters.submittedAlert.text'),
        [
          { text: t('common.yes'), style: 'cancel', onPress: go },
          { text: t('common.no') },
        ],
        true,
      );
    } else go();
  };

  /** Submit: on to the sync of the assessment, behind the same attendance check as the assessment's steps. */
  const submit = () => {
    if (!isAttendanceTakenToday(d?.attendanceData)) return ui.snackbar(t('parameters.attendanceNeeded'));
    if (isLoggedOutToday(d?.attendanceData)) return ui.snackbar(t('parameters.punchedOut'));
    let fixed = false;
    for (const p of all) {
      if (p.status !== SUBMITTED && p.status !== COMPLETED && decidedParameter(p)) {
        const reqs = p.requirements ?? [];
        if (reqs.every(q => !q || serverDecided(q))) p.status = SUBMITTED; // all of it is on the server already
        else {
          p.requirements = reqs.map(q => (q && serverDecided(q) ? adoptServerAnswers(q) : q));
          p.status = COMPLETED;
        }
        fixed = true;
      }
    }
    if (fixed) void app.update();
    nav.push('SubmitParameters');
  };

  const toggle = (i: number) =>
    setOpen(s => {
      const next = new Set(s);
      if (next.has(i)) next.delete(i);
      else next.add(i);
      return next;
    });

  return (
    <Page testID="parameters-pager">
      <HeroHeader title={t('parameters.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      {all.length === 0 ? (
        <EmptyState icon="clipboard" headline={t('parameters.emptyHeadline')} lines={[t('parameters.emptyText')]} testID="no-params-0" />
      ) : (
        <ZScroll contentContainerStyle={[styles.pageContent, { paddingBottom: 32 + bottomInset }]}>
          <Card testID="checklist-summary">
            <View style={styles.summaryHead}>
              <ProgressRing value={share} label={`${Math.round(share * 100)}%`} testID="checklist-percent" />
              <View style={styles.flex}>
                <Text style={styles.summaryOf} testID="checklist-of">
                  {t('checklist.requirementsOf', { Done: decided, Total: requirements.length })}
                </Text>
                <Text style={styles.cpLine} testID="checklist-checkpoints">
                  {t('checklist.checkpoints', { Answered: cps.answered, Total: cps.total })}
                </Text>
              </View>
            </View>
            <View style={styles.boxes}>
              {(['conforms', 'inProgress', 'nc', 'pending'] as RequirementState[]).map(s => (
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
            <ZIcon name="info" size={16} color={C.primaryText} />
            <Text style={styles.noteText}>{t('checklist.note')}</Text>
          </View>
          {all.map((p, i) => (
            <ParameterCard
              key={`${p.parameterId}-${i}`}
              p={p}
              number={parameterNo(p) || String(i + 1)}
              state={stateOfParameter(p)}
              expanded={open.has(i)}
              onToggle={() => toggle(i)}
              onOpen={(q, j) => openRequirement(p, q, j)}
              testID={`param-${i}`}
            />
          ))}
          <ZButton title={t('common.submit')} disabled={!canSubmit} onPress={submit} style={styles.submit} testID="checklist-submit" />
          {!canSubmit ? <Text style={styles.hint}>{t('parameters.submitHint')}</Text> : null}
        </ZScroll>
      )}
    </Page>
  );
}

/** A parameter: the band in its state's colour (number or tick, name, progress, chip), and its requirements when open. */
function ParameterCard({
  p,
  number,
  state,
  expanded,
  onToggle,
  onOpen,
  testID,
}: {
  p: AllottedParameters;
  /** The parameter's number on screen (its "Shown as", else its code; 2026-12-03: was the list position). */
  number: string;
  state: RequirementState;
  expanded: boolean;
  onToggle: () => void;
  onOpen: (q: RequirementDetails, index: number) => void;
  testID: string;
}) {
  const t = useT();
  const reqs = requirementsOf(p);
  const reqStates = reqs.map(requirementState);
  const done = reqStates.filter(s => s === 'conforms' || s === 'nc').length;
  const ncs = reqStates.filter(s => s === 'nc').length;
  return (
    <View style={styles.paramCard} testID={testID}>
      <Pressable style={[styles.band, expanded && reqs.length > 0 && styles.bandOpen]} onPress={onToggle} accessibilityRole="button" accessibilityState={{ expanded }} testID={`${testID}-header`}>
        <View style={[styles.numBox, { backgroundColor: state === 'conforms' ? C.success : CHIP[state].bg }]}>
          {state === 'conforms' ? (
            <ZIcon name="check" size={16} color={C.tInverse} strokeWidth={2.8} />
          ) : (
            <Text style={[styles.numText, { color: CHIP[state].fg }]} testID={`${testID}-number`}>{number}</Text>
          )}
        </View>
        <View style={styles.flex}>
          <Text style={styles.paramName}>{p.parameterName}</Text>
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
          {ncs > 0 ? <StateChip state="nc" label={t('checklist.ncCount', { Count: ncs })} testID={`${testID}-nc`} /> : null}
          {state !== 'nc' ? <StateChip state={state} testID={`${testID}-state`} /> : null}
        </View>
        <ZIcon name={expanded ? 'chevron-down' : 'chevron-right'} size={18} color={C.primaryText} />
      </Pressable>
      {expanded
        ? reqs.map((q, j) => {
            const s = reqStates[j]!;
            const c = checkpointCounts(q);
            const title = q.questionDescription?.trim() || (q.options ?? []).find(o => o?.label?.trim())?.label || t('parameters.requirementFallback', { Number: j + 1 });
            const code = requirementCode(parameterNo(p), j, q.code);
            return (
              <Pressable key={`${q.id}-${j}`} style={[styles.reqRow, j === reqs.length - 1 && styles.reqRowLast]} onPress={() => onOpen(q, j)} testID={`${testID}-req-${j}`}>
                <View style={styles.flex}>
                  <Text style={styles.clause}>{code}</Text>
                  <Text style={styles.reqTitle}>{title}</Text>
                  <Text style={styles.reqMeta} testID={`${testID}-req-${j}-checkpoints`}>
                    {t('checklist.checkpointsOf', { Answered: c.answered, Total: c.total })}
                  </Text>
                </View>
                {/* 2026-11-08: the Admin's video for the requirement. */}
                <RequirementVideoButton url={q.videoUrl} code={code} style={styles.reqVideo} />
                <StateChip state={s} testID={`${testID}-req-${j}-status`} />
                <ZIcon name="chevron-right" size={18} color={C.tMuted} />
              </Pressable>
            );
          })
        : null}
    </View>
  );
}

type Draft = { conformance: string | null; comment: string; added: PhotoInformation[]; answers: CheckpointAnswer[]; checks: EvidenceCheck[] };

/** QuestionsPagerActivity (not swipeable): one page per requirement of the parameter. */
export function QuestionsPagerScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const { params } = useRoute<{ parameterId?: string; parameterName?: string; start?: number; onResult?: () => void }>();
  const parameter = useMemo(() => (app.details?.allottedParameters ?? []).find(p => p?.parameterId != null && p.parameterId === params.parameterId) ?? null, [app.details, params.parameterId]);
  // 2026-12-14: a requirement with checkpoints is answered on the checkpoint screen only (each checkpoint with its own
  // evidences); Next / Previous here pass over it (this page listed all its evidences together).
  const all = parameter?.requirements ?? [];
  const questions = all.filter(q => q && !hasCheckpoints(q));
  const startId = all[params.start ?? 0]?.id;
  const [active, setActive] = useState(() => Math.max(0, questions.findIndex(q => q?.id === startId)));
  const drafts = useRef(new Map<string, Draft>()).current;

  useBackHandler(() => {
    if (active > 0) setActive(active - 1);
    return true; // on the first page the back button did nothing
  });

  if (!parameter || questions.length === 0) {
    return (
      <Page>
        <HeroHeader title={params.parameterName ?? ''} subtitle={app.zedId} onBack={() => nav.pop()} />
      </Page>
    );
  }

  const finishWithResult = () => {
    params.onResult?.();
    nav.pop();
  };

  /** onClick(buttonType, details, isCompleted) */
  const onClick = (type: number, details: RequirementDetails, completed: boolean) => {
    const i = questions.findIndex(q => q.id.toLowerCase() === details.id.toLowerCase());
    const j = all.findIndex(q => q?.id.toLowerCase() === details.id.toLowerCase());
    if (i >= 0 && j >= 0) {
      questions[i] = details;
      all[j] = details; // the parameter's own list (the pager pages through a filtered copy)
    }
    else ui.toast(t('questions.saveFailed'));
    if (completed) {
      const reviewNeeded = parameter.requirements!.some(q => q.reviewNeeded);
      if (type === REVIEW_BUTTON || reviewNeeded) parameter.status = IN_PROGRESS;
      else if (type === NEXT_BUTTON) parameter.status = COMPLETED;
      app.update();
      finishWithResult();
      return;
    }
    parameter.status = IN_PROGRESS;
    app.update();
    if (type === BACK_BUTTON) {
      finishWithResult();
      return;
    }
    if ((type === NEXT_BUTTON || type === REVIEW_BUTTON) && active < questions.length) setActive(Math.min(active + 1, questions.length - 1));
    else if (active > 0) setActive(active - 1);
  };

  const q = questions[active]!;
  return (
    <Page testID="questions-pager">
      <QuestionView
        key={q.id}
        question={q}
        parameterName={params.parameterName ?? ''}
        parameterCode={parameterNo(parameter) || null}
        position={active}
        count={questions.length}
        draft={drafts.get(q.id)}
        saveDraft={d => drafts.set(q.id, d)}
        onClick={onClick}
        onHome={() => nav.pop()}
      />
    </Page>
  );
}

function QuestionView({
  question,
  parameterName,
  parameterCode,
  position,
  count,
  draft,
  saveDraft,
  onClick,
  onHome,
}: {
  question: RequirementDetails;
  parameterName: string;
  parameterCode: string | null;
  position: number;
  count: number;
  draft?: Draft;
  saveDraft: (d: Draft) => void;
  onClick: (type: number, details: RequirementDetails, completed: boolean) => void;
  onHome: () => void;
}) {
  const bottomInset = useBottomInset(); // 2026-12-04: clear of the phone's navigation bar.
  const app = useSa();
  const { listed: listedMax } = photoLimits(app.details);
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const [conformance, setConformance] = useState<string | null>(draft?.conformance ?? question.conformance ?? null);
  const [comment, setComment] = useState(draft?.comment ?? question.comments ?? '');
  const [added, setAdded] = useState<PhotoInformation[]>(draft?.added ?? []);
  const [loaded, setLoaded] = useState(draft != null);
  const [radioError, setRadioError] = useState(false);
  // V4: a requirement with checkpoints is answered checkpoint by checkpoint; its conformance follows (checkpoints.ts).
  const checkpointMode = hasCheckpoints(question);
  const [answers, setAnswers] = useState<CheckpointAnswer[]>(draft?.answers ?? initialAnswers(question));
  const computed = checkpointMode ? conformanceOf(answers) : null;
  const last = position === count - 1;
  // V4 (redesign): the evidences the Admin lists, each answered and photographed (listedEvidence.ts); else free photos.
  const listed = listedOf(question);
  const listedMode = listed.length > 0;
  const [checks, setChecks] = useState<EvidenceCheck[]>(draft?.checks ?? []);
  const [point, setPoint] = useState('');

  // The added evidences of the question, read from EvidenceData when their photo is not in the parameter.
  useEffect(() => {
    if (loaded) return;
    (async () => {
      const list: PhotoInformation[] = [];
      for (const p of question.addedEvidences ?? []) {
        if (!p) continue;
        const full = !p.photo ? await app.store.evidence(app.userId, p.evidenceId) : p;
        if (full) list.push(full);
      }
      setAdded(list);
      setChecks(initialChecks(question, list));
      setLoaded(true);
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useEffect(() => {
    saveDraft({ conformance, comment, added, answers, checks });
  }, [conformance, comment, added, answers, checks, saveDraft]);

  const evidencesUnopened = () => {
    const unopened = (question.providedEvidences ?? []).some(e => e && (e.evidenceLocalUri ?? '').trim() !== '' && !e.isOpened);
    if (unopened) ui.showAlert(t('questions.openEvidencesFirst'));
    return unopened;
  };

  const pickConformance = (value: string) => {
    if (evidencesUnopened()) {
      setConformance(null);
      return;
    }
    setRadioError(false);
    setConformance(value);
  };

  const pickAnswer = (id: number, value: string) => {
    if (evidencesUnopened()) return;
    setRadioError(false);
    setAnswers(a => setAnswer(a, id, value));
  };

  /** The evidence references kept in the parameter: the photo is left out (read from EvidenceData by id), as the legacy cleared it. */
  const references = () => {
    // With evidences listed by the Admin only their photos are sent (a free photo of an earlier version is left out).
    const kept = listedMode ? added.filter(p => checks.some(c => c.available === 'Yes' && c.photoIds.includes(p.photoId))) : added;
    return kept.map(p => ({ ...p, photo: null }));
  };

  const prepareData = (): RequirementDetails | null => {
    if (checkpointMode) {
      const problem = checkpointProblem(question, answers, t, capturedEvidence(checks, listed));
      if (problem) {
        setRadioError(true);
        ui.snackbar(problem);
        return null;
      }
      const decided = conformanceOf(answers)!;
      const listedIssue = listedMode ? listedProblem(question, checks, added, answers, decided, t, listedMax) : null;
      if (listedIssue) {
        ui.snackbar(listedIssue);
        return null;
      }
      if (decided === YES && added.length === 0 && !optionalOnly(listed)) {
        ui.snackbar(t('questions.needEvidence'));
        return null;
      }
      // Comments are optional: when not conforming the server writes the checkpoints' answers as the remarks.
      return {
        ...question,
        conformance: decided,
        comments: comment.trim(),
        checkpointAnswers: answers,
        addedEvidences: references(),
        evidenceChecks: listedMode ? checksForRequest(checks) : question.evidenceChecks,
        reviewNeeded: false,
      };
    }
    if (conformance == null) {
      setRadioError(true);
      ui.snackbar(t('questions.needDetails'));
      return null;
    }
    const comments = comment.trim();
    const listedIssue = listedMode ? listedProblem(question, checks, added, [], conformance, t, listedMax) : null;
    if (listedIssue) {
      ui.snackbar(listedIssue);
      return null;
    }
    if (conformance === YES && added.length === 0 && !optionalOnly(listed)) {
      ui.snackbar(t('questions.needEvidence'));
      return null;
    }
    if (conformance === YES && comments === '' && question.remarkForYes) {
      ui.snackbar(t('questions.remarkForYes'));
      return null;
    }
    if (conformance === NO && comments === '') {
      ui.snackbar(t('questions.commentsMandatory'));
      return null;
    }
    return { ...question, conformance, comments, addedEvidences: references(), evidenceChecks: listedMode ? checksForRequest(checks) : question.evidenceChecks, reviewNeeded: false };
  };

  const save = (back: boolean) => {
    const details = prepareData();
    if (!details) return;
    onClick(back ? BACK_BUTTON : NEXT_BUTTON, details, last);
  };

  const review = () => {
    const details: RequirementDetails = { ...question, comments: comment, addedEvidences: references(), reviewNeeded: true };
    if (listedMode) details.evidenceChecks = checksForRequest(checks);
    if (checkpointMode) {
      details.checkpointAnswers = answers;
      if (computed != null) details.conformance = computed;
    } else if (conformance != null) details.conformance = conformance;
    onClick(REVIEW_BUTTON, details, last);
  };

  /** NewEvidence: a new photo ("Capture new") or one picked from the site tour ("From Site Tour"). */
  const openEvidence = (pickEvidence: boolean) =>
    nav.push('NewEvidence', {
      pickEvidence,
      onResult: async (evidenceId: string | null) => {
        if (!evidenceId) return ui.showAlert(t('questions.addEvidenceFailed'));
        const info = await app.store.evidence(app.userId, evidenceId);
        if (!info) return ui.showAlert(t('questions.addEvidenceFailed'));
        setAdded(list => [...list, info]);
      },
    });

  /** Removes a photo of the requirement (and its copy in EvidenceData when it was taken here). */
  const dropPhoto = async (photoId: string | null) => {
    const p = added.find(x => x.photoId === photoId);
    if (!p) return;
    if (p.type === EVIDENCE_ADDED) await app.store.deleteEvidence(app.userId, p.evidenceId);
    setAdded(list => list.filter(x => x !== p));
  };

  /** A photo of a listed evidence (up to 3): taken with its name filled in, or picked from the site tour. */
  const addListedPhoto = async (e: ListedEvidence) => {
    if ((checks.find(c => c.id === e.id)?.photoIds.length ?? 0) >= listedMax) return ui.toast(t('listedEvidence.maxPhotos', { Max: listedMax }));
    const choice = await ui.pickItem(e.name, [t('listedEvidence.addPhoto.capture'), t('listedEvidence.addPhoto.pick')]);
    if (choice == null) return;
    nav.push('NewEvidence', {
      pickEvidence: choice === 1,
      name: e.name,
      onResult: async (evidenceId: string | null) => {
        if (!evidenceId) return ui.showAlert(t('questions.addEvidenceFailed'));
        const info = await app.store.evidence(app.userId, evidenceId);
        if (!info) return ui.showAlert(t('questions.addEvidenceFailed'));
        setAdded(list => [...list, info]);
        setChecks(cs => cs.map(c => (c.id === e.id ? { ...c, available: 'Yes', photoIds: [...c.photoIds, info.photoId].slice(0, listedMax) } : c)));
      },
    });
  };

  const removeListedPhoto = (e: ListedEvidence, photoId: string) =>
    ui.alert(null, t('questions.deleteEvidenceConfirm'), [
      { text: t('common.cancel'), style: 'cancel' },
      {
        text: t('common.yes'),
        onPress: async () => {
          await dropPhoto(photoId);
          setChecks(cs => cs.map(c => (c.id === e.id ? { ...c, photoIds: c.photoIds.filter(id => id !== photoId) } : c)));
        },
      },
    ]);

  /** Yes / No for a listed evidence: Yes asks for a photo (when it has none), No removes its photos. */
  const answerListed = async (e: ListedEvidence, value: string) => {
    if (evidencesUnopened()) return;
    const c = checks.find(x => x.id === e.id);
    if (value === NO) {
      for (const id of c?.photoIds ?? []) await dropPhoto(id);
      setChecks(cs => cs.map(x => (x.id === e.id ? { ...x, available: 'No', photoIds: [] } : x)));
      return;
    }
    setChecks(cs => cs.map(x => (x.id === e.id ? { ...x, available: 'Yes' } : x)));
    if (!c?.photoIds.length) addListedPhoto(e);
  };

  /** Comments as bullets ("• point" lines, 500 characters in all as before). */
  const points = bulletsOf(comment);
  const addPoint = () => {
    const typed = point.trim();
    if (!typed) return;
    const next = bulletText([...points, typed]);
    if (next.length > 500) return ui.toast(t('questions.commentsTooLong', { Max: 500 }));
    setComment(next);
    setPoint('');
  };
  const removePoint = (i: number) => setComment(bulletText(points.filter((_, j) => j !== i)));

  /** The "+" tile: the legacy choice between the two. */
  const addEvidence = async () => {
    const choice = await ui.pickItem(t('questions.addEvidence.title'), [t('questions.addEvidence.addNew'), t('questions.addEvidence.pick')]);
    if (choice == null) return;
    openEvidence(choice === 1);
  };

  const deleteEvidence = (index: number) => {
    ui.alert(
      null,
      t('questions.deleteEvidenceConfirm'),
      [
        { text: t('common.cancel'), style: 'cancel' },
        {
          text: t('common.yes'),
          onPress: async () => {
            const p = added[index]!;
            if (p.type === EVIDENCE_ADDED) {
              if (await app.store.deleteEvidence(app.userId, p.evidenceId)) ui.toast(t('questions.evidenceDeleted'));
            } else {
              ui.toast(t('questions.evidenceDeleted'));
            }
            setAdded(list => list.filter((_, i) => i !== index));
          },
        },
      ],
      true,
    );
  };

  const text = (label: string, value: string | null | undefined, id: string) =>
    value != null && value.trim() !== '' ? (
      <View key={id} style={styles.earlierRow}>
        <Text style={styles.earlierLabel}>{label}</Text>
        <Text style={styles.earlierValue} testID={`q-${id}`}>
          {value}
        </Text>
      </View>
    ) : null;
  const withId = (id: string | null | undefined, v: string | null | undefined) => (v != null && v.trim() !== '' ? `${id ? id + '. ' : ''}${v}` : null);
  const full = added.length >= 5;
  const options = (question.options ?? []).filter(o => o && (o.label ?? '').trim() !== '');

  return (
    <>
      <HeroHeader
        title={parameterName}
        subtitle={app.zedId}
        onBack={() => save(true)}
        right={
          <Pressable onPress={onHome} hitSlop={10} style={styles.home} testID="home-icon" accessibilityLabel="Home">
            <ZIcon name="home" size={22} color={C.tInverse} />
          </Pressable>
        }
      />
      <ZScroll contentContainerStyle={[styles.qContent, { paddingBottom: 32 + bottomInset }]} keyboardShouldPersistTaps="handled" testID={`question-${position}`}>
        <Card>
          <View style={z.rowBetween}>
            {parameterCode ? <Badge label={t('questions.parameterBadge', { Code: parameterCode })} tone="primary" /> : <View />}
            <Text style={styles.qCount} testID="q-count">{t('questions.count', { Number: position + 1, Total: count })}</Text>
          </View>
          {question.questionDescription?.trim() || requirementVideoUrl(question.videoUrl) ? (
            <View style={styles.qTitleRow}>
              <Text style={[styles.qText, styles.qTitle]}>{question.questionDescription?.trim() ?? ''}</Text>
              {/* 2026-11-08: the Admin's video for the requirement. */}
              <RequirementVideoButton url={question.videoUrl} code={requirementCode(parameterCode, position, question.code)} style={styles.qVideo} />
            </View>
          ) : null}
          {!checkpointMode
            ? options.map((o, i) => (
                <View key={i} style={styles.optionRow}>
                  <View style={styles.bullet} />
                  <Text style={styles.optionText}>{o.label}</Text>
                </View>
              ))
            : null}
          {question.reviewNeeded || question.moreInfo?.trim() ? (
            <View style={[z.rowBetween, styles.cardFoot]}>
              {question.reviewNeeded ? <Badge label={t('questions.reviewNeeded')} tone="warning" small /> : <View />}
              {question.moreInfo?.trim() ? (
                <Pressable onPress={() => ui.showAlert(question.moreInfo!)} style={styles.moreInfo} testID="q-more-info">
                  <Text style={styles.moreInfoText}>{t('questions.moreInfo')}</Text>
                  <ZIcon name="info" size={16} color={C.primaryDark} />
                </Pressable>
              ) : null}
            </View>
          ) : null}
        </Card>

        <Card style={styles.earlier}>
          <View style={styles.earlierRow}>
            <Text style={styles.earlierLabel}>{t('questions.earlier.selectedOption')}</Text>
            <Text style={styles.earlierValue}>{question.previousSelectedOption ?? t('questions.earlier.noOption')}</Text>
          </View>
          {text(t('questions.earlier.msmeOption'), withId(question.msmeOptionId, question.msmeOption), 'msme-option')}
          {text(t('questions.earlier.msmeComment'), question.msmeComment, 'msme-comment')}
          {text(t('questions.earlier.daOption'), withId(question.daOptionId, question.daOption), 'da-option')}
          {text(t('questions.earlier.daStatus'), question.daStatus, 'da-status')}
          {text(t('questions.earlier.daComment'), question.daComment, 'da-comment')}
        </Card>

        {checkpointMode ? (
          <>
            <CheckpointList
              question={question}
              answers={answers}
              error={radioError}
              onAnswer={pickAnswer}
              onAction={(id, action) => setAnswers(a => toggleAction(a, id, action))}
              onRemarks={(id, value) => setAnswers(a => setRemarks(a, id, value))}
            />
            <SectionLabel label={t('questions.conformance')} brand right={<Text style={z.muted}>{t('checkpoint.computedFrom')}</Text>} />
            <View style={styles.computed} testID="q-computed">
              {computed === YES ? (
                <Badge label={t('checkpoint.computed.yes')} tone="success" />
              ) : computed === NO ? (
                <Badge label={t('checkpoint.computed.no')} tone="danger" />
              ) : (
                <Badge label={t('checkpoint.computed.pending')} />
              )}
              <Text style={[z.muted, styles.computedNote]}>{t('checkpoint.computedRule')}</Text>
            </View>
          </>
        ) : (
          <>
            <SectionLabel label={t('questions.conformance')} brand right={conformance == null ? <Badge label={t('questions.required')} tone="danger" small /> : undefined} />
            <View style={radioError && conformance == null ? styles.choiceError : null}>
              <ConformanceChoice value={conformance} onChange={pickConformance} options={[YES, NO]} testIDPrefix="q" />
            </View>
          </>
        )}
        <View style={styles.ncStrip}>
          {/* A Partial checkpoint makes the requirement's conformance No as well (CheckpointAnswers: Yes only when every checkpoint is Yes). */}
          <Strip text={checkpointMode ? t('checkpoint.ncNote') : t('questions.ncNote')} />
        </View>

        <SectionLabel label={t('questions.comments')} right={<CharCounter used={comment.length} limit={500} />} />
        <Card style={styles.bullets} testID="q-comments">
          {points.map((pt, i) => (
            <View key={`${i}-${pt}`} style={styles.bulletRow} testID={`q-point-${i}`}>
              <View style={styles.bulletDot} />
              <Text style={styles.bulletText}>{pt}</Text>
              <Pressable onPress={() => removePoint(i)} hitSlop={8} testID={`q-point-${i}-remove`} accessibilityLabel="Remove">
                <ZIcon name="close" size={14} color={C.tMuted} />
              </Pressable>
            </View>
          ))}
          <View style={styles.bulletAdd}>
            {/* 2026-12-14 (the product owner): voice typing in the observations. */}
            <View style={styles.bulletBox}>
              <ZedTextInput
                value={point}
                onChangeText={setPoint}
                placeholder={points.length ? t('questions.observation.placeholderMore') : t('questions.observation.placeholder')}
                placeholderTextColor={C.tMuted}
                style={styles.bulletInput}
                autoCapitalize="sentences"
                onSubmitEditing={addPoint}
                blurOnSubmit={false}
                returnKeyType="done"
                testID="q-comment"
              />
              <VoiceInputButton value={point} onChangeText={setPoint} maxLength={500} style={styles.bulletVoice} testID="q-comment" />
            </View>
            <ZButton title={t('questions.observation.add')} small variant="outline" onPress={addPoint} testID="q-comment-add" />
          </View>
        </Card>

        {listedMode ? (
          <ListedEvidenceList max={listedMax}
            listed={listed}
            checks={checks}
            photos={added}
            onAnswer={answerListed}
            onAdd={addListedPhoto}
            onRemove={removeListedPhoto}
          />
        ) : (
          <>
          <SectionLabel
            label={t('questions.evidence.label', { Count: added.length, Max: 5 })}
            brand
            right={
              <View style={styles.geo}>
                <ZIcon name="map-pin" size={12} color={C.primaryDark} />
                <Text style={styles.geoText}>{t('questions.evidence.geoTagged')}</Text>
              </View>
            }
          />
          <View style={styles.evidenceActions}>
            <ZButton title={t('questions.evidence.captureNew')} icon="camera" small disabled={full} onPress={() => openEvidence(false)} style={styles.flex} testID="q-capture-new" />
            <ZButton title={t('questions.evidence.fromSiteTour')} icon="image" variant="outline" small disabled={full} onPress={() => openEvidence(true)} style={styles.flex} testID="q-from-site-tour" />
          </View>
          <View style={styles.grid}>
            {[0, 1, 2, 3, 4].map(slot => {
              const p = added[slot];
              if (p) {
                return (
                  <View key={`${p.evidenceId}-${slot}`} style={styles.flex} testID={`q-evidence-${slot}`}>
                    <View style={styles.tile}>
                      {p.photo ? (
                        <Image source={{ uri: `data:image/jpeg;base64,${p.photo.replace(/\s/g, '')}` }} style={StyleSheet.absoluteFill} resizeMode="cover" />
                      ) : (
                        <ZIcon name="image" size={20} color={C.primary} />
                      )}
                      <View style={styles.pin}>
                        <ZIcon name="map-pin" size={10} color={C.tInverse} strokeWidth={2.4} />
                      </View>
                      <Pressable style={styles.delete} onPress={() => deleteEvidence(slot)} hitSlop={6} testID={`q-evidence-${slot}-delete`} accessibilityLabel="Delete">
                        <ZIcon name="close" size={10} color={C.tInverse} strokeWidth={2.6} />
                      </Pressable>
                    </View>
                    <Text style={styles.caption}>
                      {p.name ?? ''}
                    </Text>
                  </View>
                );
              }
              if (slot === added.length) {
                return (
                  <View key={`add-${slot}`} style={styles.flex}>
                    <Pressable style={[styles.tile, styles.tileAdd]} onPress={addEvidence} testID="q-add-evidence" accessibilityLabel={added.length === 0 ? 'Take Photo' : 'Add More'}>
                      <ZIcon name="plus" size={18} color={C.primary} />
                    </Pressable>
                  </View>
                );
              }
              return (
                <View key={`empty-${slot}`} style={styles.flex}>
                  <View style={[styles.tile, styles.tileEmpty]}>
                    <ZIcon name="plus" size={14} color={C.tMuted} />
                  </View>
                </View>
              );
            })}
          </View>
          <Text style={styles.note}>{t('questions.evidence.note')}</Text>
          </>
        )}

        <View style={styles.buttons}>
          <ZButton title={t('questions.previous')} variant="ghost" disabled={position === 0} onPress={() => onClick(PREVIOUS_BUTTON, question, false)} testID="q-previous" style={styles.navButton} />
          <ZButton title={t('questions.review')} variant="outline" onPress={review} testID="q-review" style={styles.navButton} />
          <ZButton title={last ? t('common.save') : t('questions.saveNext')} onPress={() => save(false)} testID="q-save" style={styles.navButton} />
        </View>
        <Text style={[styles.note, styles.centered]}>{t('questions.reviewNote')}</Text>
      </ZScroll>
    </>
  );
}

/** V4 (redesign): the evidences the Admin lists for the requirement: Yes (with its photo) or No for each. */
function ListedEvidenceList({
  listed,
  checks,
  photos,
  onAnswer,
  onAdd,
  onRemove,
  max,
}: {
  listed: ListedEvidence[];
  checks: EvidenceCheck[];
  photos: PhotoInformation[];
  onAnswer: (e: ListedEvidence, value: string) => void;
  onAdd: (e: ListedEvidence) => void;
  onRemove: (e: ListedEvidence, photoId: string) => void;
  /** The photos one evidence takes. */
  max: number;
}) {
  const t = useT();
  const done = listed.filter(e => {
    const c = checks.find(x => x.id === e.id);
    return c?.available === 'No' || (c?.available === 'Yes' && c.photoIds.length > 0);
  }).length;
  return (
    <>
      <SectionLabel label={t('listedEvidence.label', { Done: done, Total: listed.length })} brand right={<Text style={z.muted}>{t('listedEvidence.listedBy')}</Text>} />
      {listed.map(e => {
        const c = checks.find(x => x.id === e.id);
        const mine = (c?.photoIds ?? []).map(id => photos.find(p => p.photoId === id)).filter((p): p is PhotoInformation => !!p);
        const desk = e.verified
          ? t('listedEvidence.desktop.verified', { Verified: e.verified })
          : e.uploaded
            ? t('listedEvidence.desktop.uploaded')
            : t('listedEvidence.desktop.notUploaded');
        return (
          <Card key={e.id} style={styles.listed} testID={`ev-${e.id}`}>
            <View style={z.rowBetween}>
              <Text style={[z.title, styles.flex]}>{e.name}</Text>
              {e.mandatory ? <Badge label={t('listedEvidence.mandatory')} tone="danger" small /> : null}
            </View>
            <Text style={[z.muted, { marginTop: 2 }]}>{e.checkpoint ? t('listedEvidence.meta', { Checkpoint: e.checkpoint, Desktop: desk }) : desk}</Text>
            <Text style={styles.listedAsk}>{t('listedEvidence.availableAsk')}</Text>
            <ConformanceChoice value={c?.available ?? null} onChange={v => onAnswer(e, v)} options={[YES, NO]} testIDPrefix={`ev-${e.id}`} />
            {c?.available === 'Yes' ? (
              <View style={styles.listedPhotos}>
                {mine.map((p, i) => (
                  <Pressable key={p.photoId} style={styles.listedPhoto} onLongPress={() => onRemove(e, p.photoId)} testID={`ev-${e.id}-photo-${i}`}>
                    {p.photo ? (
                      <Image source={{ uri: `data:image/jpeg;base64,${p.photo.replace(/\s/g, '')}` }} style={StyleSheet.absoluteFill} resizeMode="cover" />
                    ) : (
                      <ZIcon name="image" size={18} color={C.primary} />
                    )}
                    <Pressable style={styles.delete} onPress={() => onRemove(e, p.photoId)} hitSlop={6} testID={`ev-${e.id}-photo-${i}-delete`} accessibilityLabel="Delete">
                      <ZIcon name="close" size={10} color={C.tInverse} strokeWidth={2.6} />
                    </Pressable>
                  </Pressable>
                ))}
                {mine.length < max ? (
                  <Pressable style={[styles.listedPhoto, styles.tileAdd]} onPress={() => onAdd(e)} testID={`ev-${e.id}-add`} accessibilityLabel="Add photo">
                    <ZIcon name="camera" size={18} color={C.primary} />
                  </Pressable>
                ) : null}
                <Text style={[z.muted, styles.flex]}>{t('listedEvidence.photoCount', { Count: mine.length, Max: max })}</Text>
              </View>
            ) : null}
            {c?.available === 'Yes' && mine.length === 0 ? <Text style={styles.listedWarn}>{t('listedEvidence.needPhoto')}</Text> : null}
            {c?.available === 'No' && !e.optional ? (
              <Text style={styles.listedNo}>{e.checkpoint ? t('listedEvidence.notAvailableCheckpoint', { Checkpoint: e.checkpoint }) : t('listedEvidence.notAvailable')}</Text>
            ) : null}
          </Card>
        );
      })}
    </>
  );
}

/** V4: the checkpoints of a requirement, each a card answered Yes / Partial / No; Partial / No take the actions needed (or a remark). */
function CheckpointList({
  question,
  answers,
  error,
  onAnswer,
  onAction,
  onRemarks,
}: {
  question: RequirementDetails;
  answers: CheckpointAnswer[];
  error: boolean;
  onAnswer: (id: number, value: string) => void;
  onAction: (id: number, action: string) => void;
  onRemarks: (id: number, value: string) => void;
}) {
  const t = useT();
  return (
    <View testID="q-checkpoints">
      <SectionLabel label={t('checkpoint.sectionLabel')} brand />
      {checkpointOptions(question).map(o => {
        const c = o.checkpoint!;
        const a = answers.find(x => x.id === o.id);
        const mandatory = c.evidences.filter(e => e.mandatory);
        const evidence =
          mandatory.length === 0
            ? t('checkpoint.evidenceNone')
            : t('checkpoint.evidenceList', {
                Evidences: mandatory
                  .map(e => t(e.uploaded ? (e.verified === NO ? 'checkpoint.evidence.refused' : 'checkpoint.evidence.verified') : 'checkpoint.evidence.notUploaded', { Name: e.name ?? '' }))
                  .join(', '),
              });
        const missing = error && !a?.answer;
        return (
          <Card key={o.id} style={[styles.checkpoint, missing && styles.checkpointError]} testID={'cp-' + o.id}>
            <View style={styles.cpHead}>
              <Text style={styles.cpTitle}>{(o.code ? o.code + '. ' : '') + (o.label ?? '')}</Text>
              {missing ? <Badge label={t('checkpoint.required')} tone="danger" small /> : null}
            </View>
            <Text style={styles.cpMeta}>{c.desktopAnswer ? t('checkpoint.metaWithDa', { Answer: c.desktopAnswer, Evidence: evidence }) : evidence}</Text>
            <AnswerChoice value={a?.answer ?? null} onChange={v => onAnswer(o.id, v)} testIDPrefix={'cp-' + o.id} />
            {a?.answer && a.answer !== YES ? (
              c.actions.length > 0 ? (
                <View style={styles.cpMore}>
                  <Text style={styles.cpLabel}>{t('checkpoint.actionsNeeded')}</Text>
                  {c.actions.map((action, i) => (
                    <TickBox key={i} label={action} checked={a.actions.includes(action)} onChange={() => onAction(o.id, action)} testID={'cp-' + o.id + '-action-' + i} />
                  ))}
                </View>
              ) : (
                <View style={styles.cpMore}>
                  <Text style={styles.cpLabel}>{t('checkpoint.whatIsNeeded')}</Text>
                  <Field value={a.remarks ?? ''} onChangeText={v => onRemarks(o.id, v)} multiline maxLength={1000} style={styles.cpRemarks} testID={'cp-' + o.id + '-remarks'} />
                </View>
              )
            ) : null}
          </Card>
        );
      })}
      <Text style={styles.cpNote}>{t('checkpoint.rule')}</Text>
    </View>
  );
}

/** The wording of each answer (the value itself stays Yes / Partial / No). */
const ANSWER_LABELS: Record<string, string> = { [YES]: 'checkpoint.answer.yes', [PARTIAL]: 'checkpoint.answer.partial', [NO]: 'checkpoint.answer.no' };

const ANSWER_TONES: Record<string, { fg: string; bg: string }> = {
  [YES]: { fg: C.success, bg: C.successBg },
  [PARTIAL]: { fg: C.warning, bg: C.warningBg },
  [NO]: { fg: C.danger, bg: C.dangerBg },
};

/** One checkpoint's Yes / Partial / No: the design's conformance radio cards, three narrower ones in a row. */
function AnswerChoice({ value, onChange, testIDPrefix }: { value: string | null; onChange: (v: string) => void; testIDPrefix: string }) {
  const t = useT();
  return (
    <View style={styles.answers}>
      {ANSWERS.map(v => {
        const on = value === v;
        const tone = ANSWER_TONES[v]!;
        return (
          <Pressable
            key={v}
            style={[styles.answer, on && { borderColor: tone.fg, backgroundColor: tone.bg }, on && styles.answerOn]}
            onPress={() => onChange(v)}
            accessibilityRole="radio"
            accessibilityState={{ selected: on }}
            testID={`${testIDPrefix}-${v.toLowerCase()}`}
          >
            <View style={[styles.radio, { borderColor: on ? tone.fg : C.border }]}>{on ? <View style={[styles.radioDot, { backgroundColor: tone.fg }]} /> : null}</View>
            <Text style={[styles.answerText, on && { color: tone.fg }, on && styles.answerTextOn]}>{t(ANSWER_LABELS[v]!)}</Text>
          </Pressable>
        );
      })}
    </View>
  );
}

/** A tick box with an optional label (rounded square, green when ticked); also used by the sync screen. */
export function TickBox({ label, checked, onChange, testID }: { label?: string; checked: boolean; onChange: (checked: boolean) => void; testID?: string }) {
  return (
    <Pressable style={styles.tickRow} onPress={() => onChange(!checked)} accessibilityRole="checkbox" accessibilityState={{ checked }} hitSlop={6} testID={testID}>
      <View style={[styles.tick, checked && styles.tickOn]}>{checked ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} /> : null}</View>
      {label ? <Text style={styles.tickLabel}>{label}</Text> : null}
    </Pressable>
  );
}

const styles = StyleSheet.create({
  flex: { flex: 1 },
  centered: { textAlign: 'center', marginTop: 12 },
  // checklist (09)
  pageContent: { padding: 16, paddingBottom: 32 },
  summaryHead: { flexDirection: 'row', alignItems: 'center', gap: 16 },
  summaryOf: { fontSize: 15, fontWeight: '800', color: C.tPrimary },
  boxes: { flexDirection: 'row', gap: 8, marginTop: 16 },
  box: { flex: 1, borderRadius: 12, borderWidth: 1, borderColor: C.divider, backgroundColor: C.surface, paddingVertical: 10, paddingHorizontal: 4, alignItems: 'center' },
  boxValue: { fontSize: 20, fontWeight: '800' },
  boxLabel: { fontSize: 11, fontWeight: '700', marginTop: 2, textAlign: 'center', color: C.tSecondary },
  cpLine: { fontSize: 12, fontWeight: '500', color: C.tMuted, marginTop: 4 },
  infoNote: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.primaryBg, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 10, marginBottom: 12 },
  noteText: { flex: 1, fontSize: 12, fontWeight: '600', color: C.primaryText },
  paramCard: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.divider, overflow: 'hidden', marginBottom: 10, elevation: 1 },
  band: { flexDirection: 'row', alignItems: 'center', gap: 10, paddingHorizontal: 12, paddingVertical: 12, backgroundColor: C.surface },
  bandOpen: { borderBottomWidth: 1, borderBottomColor: C.divider },
  numBox: { minWidth: 32, height: 32, paddingHorizontal: 4, borderRadius: 9, alignItems: 'center', justifyContent: 'center' },
  numText: { fontSize: 13, fontWeight: '800' },
  paramName: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  paramProgressRow: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 7 },
  paramTrack: { flex: 1 },
  paramDone: { fontSize: 11, fontWeight: '700', color: C.tSecondary },
  paramChips: { alignItems: 'flex-end', gap: 4 },
  chip: { borderRadius: 11, paddingHorizontal: 8, paddingVertical: 3 },
  chipText: { fontSize: 11, fontWeight: '800' },
  reqRowLast: { borderBottomWidth: 0 },
  reqMeta: { fontSize: 11, fontWeight: '500', color: C.tMuted, marginTop: 4 },
  reqRow: { flexDirection: 'row', alignItems: 'center', gap: 8, backgroundColor: C.surface, borderBottomWidth: 1, borderBottomColor: C.divider, paddingLeft: 14, paddingRight: 10, paddingVertical: 12 },
  clause: { fontSize: 12, fontWeight: '800', color: C.primaryText, letterSpacing: 0.3 },
  reqTitle: { fontSize: 13, fontWeight: '500', color: C.tPrimary, marginTop: 3, lineHeight: 19 },
  reqVideo: { marginLeft: 0, marginRight: 8 },
  qTitleRow: { flexDirection: 'row', alignItems: 'flex-start' },
  qTitle: { flex: 1, flexShrink: 1 },
  qVideo: { marginTop: 8 },
  submit: { minHeight: 52, borderRadius: 12 },
  hint: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginTop: 8 },
  // checklist item (10)
  home: { width: 40, height: 40, borderRadius: 12, backgroundColor: C.heroOverlay, alignItems: 'center', justifyContent: 'center' },
  qContent: { padding: 16, paddingBottom: 32 },
  qCount: { fontSize: 12, fontWeight: '600', color: C.tMuted },
  qText: { fontSize: 14, color: C.tPrimary, marginTop: 12, lineHeight: 20 },
  optionRow: { flexDirection: 'row', alignItems: 'flex-start', marginTop: 10 },
  bullet: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.primary, marginTop: 7, marginRight: 10 },
  optionText: { flex: 1, fontSize: 14, color: C.tPrimary, lineHeight: 20 },
  cardFoot: { marginTop: 10 },
  moreInfo: { flexDirection: 'row', alignItems: 'center', gap: 4 },
  moreInfoText: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  earlier: { paddingVertical: 6 },
  earlierRow: { paddingVertical: 6, borderBottomColor: C.divider, borderBottomWidth: 1 },
  earlierLabel: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.3 },
  earlierValue: { fontSize: 14, color: C.tPrimary, marginTop: 2 },
  computed: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.surface, borderRadius: 10, borderWidth: 1, borderColor: C.border, padding: 12 },
  computedNote: { marginLeft: 10, flex: 1 },
  choiceError: { borderRadius: 12, borderWidth: 1, borderColor: C.danger, padding: 2 },
  ncStrip: { marginTop: 12 },
  geo: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.primaryBg, borderRadius: 9, height: 18, paddingHorizontal: 8, gap: 4 },
  geoText: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  evidenceActions: { flexDirection: 'row', gap: 8, marginBottom: 10 },
  grid: { flexDirection: 'row', gap: 6 },
  tile: { aspectRatio: 1, borderRadius: 8, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', overflow: 'hidden' },
  tileAdd: { backgroundColor: C.surface, borderWidth: 1, borderColor: C.primary },
  bullets: { paddingVertical: 8 },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', paddingVertical: 5, gap: 8 },
  bulletDot: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.primary, marginTop: 7 },
  bulletText: { flex: 1, fontSize: 14, color: C.tPrimary },
  bulletAdd: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 6 },
  bulletBox: { flex: 1, flexDirection: 'row', alignItems: 'center', minHeight: 40, borderColor: C.border, borderWidth: 1, borderRadius: 8, paddingLeft: 10, paddingRight: 4 },
  bulletInput: { flex: 1, minHeight: 38, fontSize: 14, color: C.tPrimary, paddingVertical: 6 },
  bulletVoice: { padding: 4 },
  listed: { marginBottom: 10 },
  listedAsk: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginTop: 10, marginBottom: 6 },
  listedPhotos: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 10 },
  listedPhoto: { width: 52, height: 52, borderRadius: 8, overflow: 'hidden', alignItems: 'center', justifyContent: 'center', backgroundColor: C.muted },
  listedWarn: { fontSize: 12, color: C.warning, marginTop: 6 },
  listedNo: { fontSize: 12, color: C.danger, marginTop: 6 },
  tileEmpty: { backgroundColor: C.surface, borderWidth: 1, borderColor: C.border },
  pin: { position: 'absolute', top: 4, right: 4, width: 16, height: 16, borderRadius: 8, backgroundColor: C.primary, alignItems: 'center', justifyContent: 'center' },
  delete: { position: 'absolute', bottom: 4, right: 4, width: 18, height: 18, borderRadius: 9, backgroundColor: C.danger, borderWidth: 2, borderColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  caption: { fontSize: 11, color: C.tSecondary, textAlign: 'center', marginTop: 4 },
  note: { fontSize: 11, color: C.tMuted, marginTop: 12 },
  buttons: { flexDirection: 'row', gap: 8, marginTop: 14 },
  navButton: { flex: 1, paddingHorizontal: 6 },
  // checkpoints
  checkpoint: { borderWidth: 1, borderColor: C.border },
  checkpointError: { borderColor: C.danger },
  cpHead: { flexDirection: 'row', alignItems: 'flex-start' },
  cpTitle: { flex: 1, fontSize: 14, fontWeight: '700', color: C.tPrimary, marginRight: 8 },
  cpMeta: { fontSize: 12, color: C.tSecondary, marginTop: 4 },
  cpMore: { marginTop: 10 },
  cpLabel: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.5, marginBottom: 4 },
  cpRemarks: { marginBottom: 0 },
  cpNote: { fontSize: 11, color: C.tMuted, marginBottom: 8 },
  answers: { flexDirection: 'row', gap: 8, marginTop: 10 },
  answer: { flex: 1, minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, flexDirection: 'row', alignItems: 'center', paddingHorizontal: 10 },
  answerOn: { borderWidth: 2 },
  radio: { width: 18, height: 18, borderRadius: 9, borderWidth: 2, alignItems: 'center', justifyContent: 'center', marginRight: 8 },
  radioDot: { width: 9, height: 9, borderRadius: 5 },
  answerText: { fontSize: 14, color: C.tPrimary },
  answerTextOn: { fontWeight: '700' },
  tickRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 6 },
  tick: { width: 22, height: 22, borderRadius: 6, borderWidth: 2, borderColor: C.border, alignItems: 'center', justifyContent: 'center' },
  tickOn: { backgroundColor: C.success, borderColor: C.success },
  tickLabel: { flex: 1, fontSize: 14, color: C.tPrimary, marginLeft: 10 },
});
