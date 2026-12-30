import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { useBackHandler, useNavigation, useRoute, useUi, VoiceInputButton, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { actionsFor, capturedEvidence, checkpointOptions, checkpointProblem, conformanceOf, initialAnswers, PARTIAL, requirementCode } from '../checkpoints';
import { bulletsOf, bulletText, checksForRequest, evidenceCheckpoints, initialChecks, listedOf, listedProblem, MAX_EVIDENCE_PHOTOS, optionalOnly, type EvidenceCheck } from '../listedEvidence';
import { COMPLETED, IN_PROGRESS, NO, YES, parameterNo, type CheckpointAnswer, type ListedEvidence, type Option, type PhotoInformation, type RequirementDetails } from '../models';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { Badge, C, Card, HeroHeader, Page, z, ZButton, ZIcon, ZScroll, useBottomInset } from '../ui/zed';
import { TickBox } from './ParametersScreens';
import { base64Uri } from './MeetingScreens';

/** The remarks' limit (each checkpoint's points, joined as "• point" lines). */
const REMARKS_MAX = 500;
/** 2026-12-04: photos a checkpoint takes when the Admin listed no evidence for it. */
export const FREE_PHOTOS_MAX = 5;

/** The requirement's remarks the server keeps (CheckpointAnswers.MaxRequirementRemarks). */
const REQUIREMENT_REMARKS_MAX = 2000;

const ANSWER_FILL: Record<string, string> = { [YES]: C.success, [PARTIAL]: C.warning, [NO]: C.danger };
const ANSWER_LABEL: Record<string, string> = { [YES]: 'checkpoint.answer.yes', [PARTIAL]: 'checkpoint.answer.partial', [NO]: 'checkpoint.answer.no' };

type StepErrors = { answer?: string; evidence?: string; actions?: string; remarks?: string };

/**
 * 2026-12-02 (approved redesign): a requirement answered one checkpoint per screen. Each checkpoint: Yes / Partial / No, then
 * the evidence the Admin listed for it (Yes: required; Partial: optional; No: hidden), its action points (No: all, fixed; Partial:
 * all ticked, the assessor may untick; Yes: none) and remarks as bullet points (required). "Save and next" keeps the answers on
 * the phone; the last checkpoint's "Submit requirement" decides the requirement (all Yes conforms, else an NC) and returns to
 * the checklist. The server's rules and request as before (SA/SubmitParameter from Sync Assessment).
 */
export function CheckpointFlowScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const { params } = useRoute<{ parameterId?: string | null; requirementId?: string; onResult?: () => void }>();
  const parameter = useMemo(
    () => (app.details?.allottedParameters ?? []).find(p => p?.parameterId != null && p.parameterId === params.parameterId) ?? null,
    [app.details, params.parameterId],
  );
  const reqIndex = (parameter?.requirements ?? []).findIndex(q => q?.id === params.requirementId);
  const question = reqIndex >= 0 ? parameter!.requirements![reqIndex]! : null;
  const options = useMemo(() => (question ? checkpointOptions(question) : []), [question]);
  const listed = useMemo(() => (question ? listedOf(question) : []), [question]);
  // 2026-12-14 (approved): each listed evidence on its own checkpoint (an untied one on its best match, never all on the last).
  const placed = useMemo(() => evidenceCheckpoints(options, listed), [options, listed]);
  const [answers, setAnswers] = useState<CheckpointAnswer[]>(() => (question ? initialAnswers(question) : []));
  const [added, setAdded] = useState<PhotoInformation[]>([]);
  const [checks, setChecks] = useState<EvidenceCheck[]>([]);
  const [step, setStep] = useState(() => {
    const first = (question ? initialAnswers(question) : []).findIndex(a => !a.answer);
    return first >= 0 ? first : 0;
  });
  const [errors, setErrors] = useState<StepErrors>({});
  const [point, setPoint] = useState('');
  // 2026-12-04 (ZED SA audit): leaving waits for the photos to load; what the screen opened with tells what changed; one leave only.
  const [loaded, setLoaded] = useState(false);
  const opened = useRef<string | null>(null);
  const leaving = useRef(false);

  // The requirement's photos, read from EvidenceData when their image is not in the parameter; the listed evidences' answers.
  useEffect(() => {
    if (!question) return;
    (async () => {
      const list: PhotoInformation[] = [];
      for (const p of question.addedEvidences ?? []) {
        if (!p) continue;
        const full = !p.photo ? await app.store.evidence(app.userId, p.evidenceId) : p;
        // A photo already synced has no row on the phone any more: its reference stays (shown as an icon), it is on the server.
        list.push(full ?? p);
      }
      const startChecks = initialChecks(question, list);
      opened.current = JSON.stringify({ answers: initialAnswers(question), checks: startChecks });
      setAdded(list);
      setChecks(startChecks);
      // Drafts of an older build kept the free photos for the whole requirement: each answered checkpoint now keeps them as its own.
      const legacy = listed.length === 0 && list.length > 0 && !(question.checkpointAnswers ?? []).some(a => (a.photoIds ?? []).length > 0);
      if (legacy) {
        const ids = list.map(p => p.photoId).slice(0, FREE_PHOTOS_MAX);
        setAnswers(as => as.map(a => (a.answer && a.answer !== NO ? { ...a, photoIds: ids } : a)));
      }
      setLoaded(true);
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useBackHandler(() => {
    void leave();
    return true;
  });

  if (!parameter || !question || options.length === 0) {
    return (
      <Page>
        <HeroHeader title={parameter?.parameterName ?? ''} subtitle={app.zedId} onBack={() => nav.pop()} />
      </Page>
    );
  }

  const code = requirementCode(parameterNo(parameter), reqIndex, question.code);
  const count = options.length;
  const option = options[step]!;
  const cp = option.checkpoint!;
  const answer = answers[step]!;
  const last = step === count - 1;
  const linked = (o: Option) => listed.filter(e => placed.get(e.id) === o);
  // 2026-12-04 (the product owner): "In case of yes, evidence should be mandatory. If there is no evidence in admin, keep the
  // option to capture evidence maximum up to 5 pictures": a checkpoint without listed evidence takes its own photos (up to 5).
  const isFree = (k: number) => linked(options[k]!).length === 0;
  const ownPhotos = (k: number, list: CheckpointAnswer[] = answers) => added.filter(p => (list[k]?.photoIds ?? []).includes(p.photoId));

  const evidencesUnopened = () => {
    const unopened = (question.providedEvidences ?? []).some(e => e && (e.evidenceLocalUri ?? '').trim() !== '' && !e.isOpened);
    if (unopened) ui.showAlert(t('questions.openEvidencesFirst'));
    return unopened;
  };

  const update = (change: (a: CheckpointAnswer) => CheckpointAnswer) => setAnswers(list => list.map((a, i) => (i === step ? change(a) : a)));

  const pick = (value: string) => {
    if (evidencesUnopened()) return;
    setErrors(e => ({ ...e, answer: undefined }));
    update(a => ({ ...a, answer: value, actions: actionsFor(cp, value, a.answer === PARTIAL && value === PARTIAL ? a.actions : []) }));
  };

  const toggle = (action: string) => {
    if (answer.answer !== PARTIAL) return; // No: every action point, fixed
    setErrors(e => ({ ...e, actions: undefined }));
    update(a => ({ ...a, actions: a.actions.includes(action) ? a.actions.filter(x => x !== action) : cp.actions.filter(x => x === action || a.actions.includes(x)) }));
  };

  // Remarks as bullets ("• point" lines).
  const points = bulletsOf(answer.remarks);
  const addPoint = () => {
    const typed = point.trim();
    if (!typed) return;
    const next = bulletText([...points, typed]);
    if (next.length > REMARKS_MAX) return ui.toast(t('cpflow.error.remarksTooLong', { Max: REMARKS_MAX }));
    setErrors(e => ({ ...e, remarks: undefined }));
    update(a => ({ ...a, remarks: next }));
    setPoint('');
  };
  const removePoint = (i: number) => update(a => ({ ...a, remarks: bulletText(points.filter((_, j) => j !== i)) || null }));

  const photosOf = (e: ListedEvidence) => checks.find(c => c.id === e.id)?.photoIds ?? [];

  /** A photo of a listed evidence (up to 3): taken with its name filled in, or picked from the site tour (as before). */
  const capture = async (e: ListedEvidence) => {
    if (photosOf(e).length >= MAX_EVIDENCE_PHOTOS) return ui.toast(t('listedEvidence.maxPhotos', { Max: MAX_EVIDENCE_PHOTOS }));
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
        setChecks(cs => cs.map(c => (c.id === e.id ? { ...c, available: 'Yes', photoIds: [...c.photoIds, info.photoId].slice(0, MAX_EVIDENCE_PHOTOS) } : c)));
        setErrors(x => ({ ...x, evidence: undefined }));
      },
    });
  };

  /** A free evidence photo of the requirement (no evidence listed by the Admin): new, or from the site tour. */
  const captureFree = async () => {
    if (ownPhotos(step).length >= FREE_PHOTOS_MAX) return ui.toast(t('listedEvidence.maxPhotos', { Max: FREE_PHOTOS_MAX }));
    const keep = answer.photoIds ?? [];
    const choice = await ui.pickItem(t('questions.addEvidence.title'), [t('questions.addEvidence.addNew'), t('questions.addEvidence.pick')]);
    if (choice == null) return;
    nav.push('NewEvidence', {
      pickEvidence: choice === 1,
      onResult: async (evidenceId: string | null) => {
        if (!evidenceId) return ui.showAlert(t('questions.addEvidenceFailed'));
        const info = await app.store.evidence(app.userId, evidenceId);
        if (!info) return ui.showAlert(t('questions.addEvidenceFailed'));
        setAdded(list => [...list, info]);
        update(a => ({ ...a, photoIds: [...keep, info.photoId].slice(0, FREE_PHOTOS_MAX) }));
        setErrors(x => ({ ...x, evidence: undefined }));
      },
    });
  };

  /** 2026-12-04: a photo taken for a listed evidence or a checkpoint taken off again (after asking), to capture another. */
  const confirmRemove = (onYes: () => void) =>
    ui.alert(null, t('cpflow.removePhotoConfirm'), [{ text: t('common.no'), style: 'cancel' }, { text: t('common.yes'), onPress: onYes }], true);
  const removeListedPhoto = (e: ListedEvidence, photo: PhotoInformation) =>
    confirmRemove(() =>
      setChecks(cs =>
        cs.map(c => {
          if (c.id !== e.id) return c;
          const left = c.photoIds.filter(id => id !== photo.photoId);
          return { ...c, photoIds: left, available: left.length > 0 ? 'Yes' : null };
        }),
      ),
    );
  const removeFreePhoto = (photo: PhotoInformation) =>
    confirmRemove(() => {
      update(a => ({ ...a, photoIds: (a.photoIds ?? []).filter(id => id !== photo.photoId) }));
    });

  /** The problems of one checkpoint (an answer; Yes: its evidence; Partial / No: an action point when the Admin gave some; remarks). */
  const problemsOf = (k: number, list: CheckpointAnswer[]): StepErrors => {
    const o = options[k]!;
    const c = o.checkpoint!;
    const a = list[k]!;
    const out: StepErrors = {};
    if (!a.answer) out.answer = t('cpflow.error.answer');
    if (a.answer === YES) {
      const missing = linked(o).find(e => !e.optional && photosOf(e).length === 0);
      if (missing) out.evidence = t('cpflow.error.evidence', { Evidence: missing.name });
      else if (isFree(k) && ownPhotos(k, list).length === 0) out.evidence = t('cpflow.error.photo');
      const name = t('checkpoint.problem.name', { Code: o.code ?? '' });
      // 2026-12-15: an evidence photographed here counts, whether or not the unit uploaded it.
      const mandatory = c.evidences.filter(e => e.mandatory && !capturedEvidence(checks, listed)(e));
      const notUploaded = mandatory.find(e => !e.uploaded);
      const refused = mandatory.find(e => e.verified === NO);
      if (!out.evidence && notUploaded) out.evidence = t('checkpoint.problem.notUploaded', { Checkpoint: name, Evidence: notUploaded.name ?? '' });
      else if (!out.evidence && refused) out.evidence = t('checkpoint.problem.notVerified', { Checkpoint: name, Evidence: refused.name ?? '' });
    } else if (a.answer && c.actions.length > 0 && a.actions.length === 0) out.actions = t('cpflow.error.actions');
    if (a.answer && bulletsOf(a.remarks).length === 0) out.remarks = t('cpflow.error.remarks');
    return out;
  };

  /** The listed evidences' answers as sent: photos where taken (not for a checkpoint answered No), else not available. */
  const finalChecks = (): EvidenceCheck[] =>
    listed.map(e => {
      const c = checks.find(x => x.id === e.id) ?? { id: e.id, available: null, photoIds: [] };
      const o = placed.get(e.id);
      const no = !!o && answers[options.indexOf(o)]?.answer === NO;
      return c.photoIds.length > 0 && !no ? { id: e.id, available: 'Yes', photoIds: c.photoIds } : { id: e.id, available: 'No', photoIds: [] };
    });

  /** The photo references kept in the parameter (the image is read from EvidenceData by id, as before). */
  const references = (kept: EvidenceCheck[]) => {
    // The checkpoints' own photos go too (not for a checkpoint answered No).
    const own = new Set(answers.flatMap(a => (a.answer && a.answer !== NO ? a.photoIds ?? [] : [])));
    const list =
      listed.length > 0 ? added.filter(p => own.has(p.photoId) || kept.some(c => c.available === 'Yes' && c.photoIds.includes(p.photoId))) : added.filter(p => own.has(p.photoId));
    return list.map(p => ({ ...p, photo: null }));
  };

  const persist = (details: RequirementDetails, completed: boolean) => {
    parameter.requirements![reqIndex] = details;
    const reqs = parameter.requirements!.filter(Boolean);
    const decided = reqs.every(q => !!q!.conformance && !q!.reviewNeeded);
    parameter.status = completed && decided ? COMPLETED : IN_PROGRESS;
    return app.update();
  };

  /** Keeps the answers so far on the phone (no decision yet). */
  const saveDraft = () => {
    const kept = finalChecks();
    return persist({ ...question, conformance: null, checkpointAnswers: answers, addedEvidences: references(kept), evidenceChecks: checksForRequest(kept) }, false);
  };

  /**
   * 2026-12-04 (the product owner: "I have captured all the evidence but still final submit button is not active"): leaving a
   * requirement whose checkpoints are all answered decides it (when nothing is missing), as Submit requirement does; the
   * checklist's Submit waits for every requirement to be decided.
   */
  const leave = async () => {
    if (leaving.current) return;
    leaving.current = true;
    try {
      // Before the photos are read nothing is saved (a draft then would lose the photo links).
      if (loaded) {
        // Answers, remarks, action points, the checkpoints' photos and the listed evidences' photos alike.
        const changed = JSON.stringify({ answers, checks }) !== opened.current;
        const complete = answers.every(a => !!a.answer);
        if (complete && (changed || question.conformance !== conformanceOf(answers))) {
          const d = decision();
          if ('details' in d) await persist(d.details, true);
          else await saveDraft();
        } else if (changed) await saveDraft();
      }
    } catch (e) {
      leaving.current = false;
      throw e;
    }
    params.onResult?.();
    nav.pop();
  };

  const saveNext = async () => {
    const problems = problemsOf(step, answers);
    setErrors(problems);
    if (Object.keys(problems).length > 0) return;
    await saveDraft();
    setPoint('');
    setStep(step + 1);
  };

  /** The requirement decided (every checkpoint without a problem, the server's rules met), else the first problem. */
  const decision = (): { details: RequirementDetails } | { step: number; errors: StepErrors } | { problem: string } => {
    for (let k = 0; k < count; k++) {
      const problems = problemsOf(k, answers);
      if (Object.keys(problems).length > 0) return { step: k, errors: problems };
    }
    // The server's rules once more (the same wording as it answers).
    const decided = conformanceOf(answers)!;
    const kept = finalChecks();
    const problem = checkpointProblem(question, answers, t, capturedEvidence(kept, listed)) ?? (listed.length > 0 ? listedProblem(question, kept, added, answers, decided, t) : null);
    if (problem) return { problem };
    const comments = bulletText(answers.flatMap(a => bulletsOf(a.remarks)));
    return {
      details: {
        ...question,
        conformance: decided,
        comments: comments.length <= REQUIREMENT_REMARKS_MAX ? comments : '',
        checkpointAnswers: answers,
        addedEvidences: references(kept),
        evidenceChecks: checksForRequest(kept),
        reviewNeeded: false,
      },
    };
  };

  const submitRequirement = async () => {
    if (leaving.current || !loaded) return;
    const d = decision();
    if ('step' in d) {
      setStep(d.step);
      setErrors(d.errors);
      return;
    }
    if ('problem' in d) return ui.snackbar(d.problem);
    leaving.current = true;
    await persist(d.details, true);
    params.onResult?.();
    nav.pop();
  };

  const evidenceShown = answer.answer === YES || answer.answer === PARTIAL;
  const evidenceHere = linked(option);
  const evidenceRequired = answer.answer === YES && !optionalOnly(evidenceHere);

  return (
    <Page testID="checkpoint-flow">
      <HeroHeader title={t('cpflow.header', { Parameter: parameter.parameterName ?? '', Code: code })} subtitle={t('cpflow.stepOf', { Number: step + 1, Total: count })} onBack={() => void leave()} />
      <ZScroll contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled" testID={`checkpoint-${step}`}>
        <Card>
          <View style={z.rowBetween}>
            <Text style={styles.reqTitle}>{t('cpflow.requirement', { Code: code })}</Text>
            <RequirementVideoButton url={question.videoUrl} code={code} />
          </View>
          {question.questionDescription?.trim() ? <Text style={styles.reqText}>{question.questionDescription.trim()}</Text> : null}
          {question.reviewNeeded ? (
            <View style={{ flexDirection: 'row', marginTop: 6 }}>
              <Badge label={t('questions.reviewNeeded')} tone="warning" soft small />
            </View>
          ) : null}
          <View style={styles.steps} testID="cp-steps">
            {answers.map((a, i) => (
              <View
                key={i}
                style={[styles.stepSeg, a.answer ? { backgroundColor: ANSWER_FILL[a.answer] } : null, i === step && styles.stepCurrent]}
                testID={`cp-step-${i}`}
              />
            ))}
          </View>
        </Card>

        <Card style={errors.answer || errors.evidence || errors.actions || errors.remarks ? styles.cardError : null} testID="cp-card">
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
              <View style={z.rowBetween}>
                <Text style={styles.caps}>
                  {t('cpflow.evidence')}
                  {evidenceRequired ? <Text style={styles.star}> *</Text> : null}
                </Text>
                <Text style={styles.sectionNote}>{evidenceRequired ? t('cpflow.evidenceRequired') : answer.answer === YES ? t('cpflow.ev.optional') : t('cpflow.evidenceOptional')}</Text>
              </View>
              {/* 2026-12-04 (the product owner): a line between the evidences, and the photos taken shown under each. */}
              {evidenceHere.length > 0 ? (
                evidenceHere.map((e, i) => {
                  const ids = photosOf(e);
                  return (
                    <View key={e.id} style={[styles.evBlock, i > 0 && styles.evBlockDivider]} testID={`cp-ev-${e.id}`}>
                      <View style={styles.evRow}>
                        <Text style={styles.evName}>{e.name}</Text>
                        {ids.length < MAX_EVIDENCE_PHOTOS ? (
                          <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={() => capture(e)} accessibilityRole="button" testID={`cp-ev-${e.id}-capture`}>
                            <ZIcon name="camera" size={14} color={C.tInverse} />
                            <Text style={styles.captureText}>{t('cpflow.capture')}</Text>
                          </Pressable>
                        ) : null}
                      </View>
                      <EvidenceStatus evidence={e} testID={`cp-ev-${e.id}`} />
                      <PhotoStrip
                        photos={ids.map(id => added.find(p => p.photoId === id)).filter((p): p is PhotoInformation => !!p)}
                        max={MAX_EVIDENCE_PHOTOS}
                        onRemove={photo => removeListedPhoto(e, photo)}
                        testID={`cp-ev-${e.id}`}
                      />
                    </View>
                  );
                })
              ) : (
                <View style={styles.evBlock} testID="cp-ev-free">
                  <View style={styles.evRow}>
                    <Text style={styles.evName}>{t('questions.evidence.label', { Count: ownPhotos(step).length, Max: FREE_PHOTOS_MAX })}</Text>
                    {ownPhotos(step).length < FREE_PHOTOS_MAX ? (
                      <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={captureFree} accessibilityRole="button" testID="cp-ev-free-capture">
                        <ZIcon name="camera" size={14} color={C.tInverse} />
                        <Text style={styles.captureText}>{t('cpflow.capture')}</Text>
                      </Pressable>
                    ) : null}
                  </View>
                  <PhotoStrip photos={ownPhotos(step)} max={FREE_PHOTOS_MAX} onRemove={removeFreePhoto} testID="cp-ev-free" />
                </View>
              )}
              {errors.evidence ? <Text style={styles.error}>{errors.evidence}</Text> : null}
            </View>
          ) : null}

          {(answer.answer === NO || answer.answer === PARTIAL) && cp.actions.length > 0 ? (
            <View style={styles.section} testID="cp-actions">
              <View style={z.rowBetween}>
                <Text style={styles.caps}>{t('cpflow.actions')}</Text>
                <Text style={styles.sectionNote}>{answer.answer === NO ? t('cpflow.actionsFixed') : t('cpflow.actionsUntick')}</Text>
              </View>
              {cp.actions.map((action, i) => (
                <TickBox
                  key={action}
                  label={action}
                  checked={answer.actions.includes(action)}
                  onChange={() => toggle(action)}
                  testID={`cp-action-${i}`}
                />
              ))}
              {errors.actions ? <Text style={styles.error}>{errors.actions}</Text> : null}
            </View>
          ) : null}

          <View style={styles.section} testID="cp-remarks">
            <View style={z.rowBetween}>
              <Text style={styles.caps}>
                {t('cpflow.remarks')}
                <Text style={styles.star}> *</Text>
              </Text>
              <Text style={styles.sectionNote}>{`${(answer.remarks ?? '').length}/${REMARKS_MAX}`}</Text>
            </View>
            {points.map((pt, i) => (
              <View key={`${i}-${pt}`} style={styles.bulletRow} testID={`cp-point-${i}`}>
                <View style={styles.bulletDot} />
                <Text style={styles.bulletText}>{pt}</Text>
                <Pressable onPress={() => removePoint(i)} hitSlop={8} accessibilityLabel="Remove" testID={`cp-point-${i}-remove`}>
                  <ZIcon name="close" size={14} color={C.tMuted} />
                </Pressable>
              </View>
            ))}
            <View style={styles.bulletAdd}>
              {/* 2026-12-14 (the product owner): voice typing in the checkpoint's remarks. */}
              <View style={styles.bulletBox}>
                <ZedTextInput
                  value={point}
                  onChangeText={setPoint}
                  placeholder={t('cpflow.remarksPlaceholder')}
                  placeholderTextColor={C.tMuted}
                  style={styles.bulletInput}
                  autoCapitalize="sentences"
                  onSubmitEditing={addPoint}
                  blurOnSubmit={false}
                  returnKeyType="done"
                  testID="cp-remark"
                />
                <VoiceInputButton value={point} onChangeText={setPoint} maxLength={REMARKS_MAX} style={styles.bulletVoice} testID="cp-remark" />
              </View>
              <ZButton title={t('cpflow.addPoint')} small variant="outline" onPress={addPoint} testID="cp-remark-add" />
            </View>
            {errors.remarks ? <Text style={styles.error}>{errors.remarks}</Text> : null}
          </View>
        </Card>
      </ZScroll>
      {/* 2026-12-03: clear of the phone's navigation bar (Submit requirement was half hidden behind it). */}
      {/* 2026-12-14 (the product owner): no requirement result summary above the buttons. */}
      <View style={[styles.footer, { paddingBottom: 14 + bottomInset }]}>
        <View style={styles.footerButtons}>
          <ZButton title={t('cpflow.previous')} variant="outline" disabled={step === 0} onPress={() => (setErrors({}), setStep(step - 1))} style={styles.flex} testID="cp-previous" />
          {last ? (
            <ZButton title={t('cpflow.submitRequirement')} onPress={submitRequirement} style={[styles.flex, styles.submit]} testID="cp-submit" />
          ) : (
            <ZButton title={t('cpflow.saveNext')} onPress={saveNext} style={styles.flex} testID="cp-save-next" />
          )}
        </View>
      </View>
    </Page>
  );
}

/**
 * 2026-12-14 (approved design): what the unit and the desktop assessor did with a listed evidence, as chips under its name
 * (before, the assessor only learnt it from the error after Save).
 */
function EvidenceStatus({ evidence: e, testID }: { evidence: ListedEvidence; testID: string }) {
  const t = useT();
  const verified = (e.verified ?? '').trim().toLowerCase();
  const chips: { key: string; bg: string; fg: string; id: string }[] = [];
  if (e.mandatory) chips.push({ key: 'cpflow.ev.mandatory', bg: C.dangerBg, fg: C.dangerText, id: 'mandatory' });
  else if (e.optional) chips.push({ key: 'cpflow.ev.optional', bg: C.muted, fg: C.tSecondary, id: 'optional' });
  chips.push(e.uploaded ? { key: 'cpflow.ev.uploaded', bg: C.successBg, fg: C.successText, id: 'uploaded' } : { key: 'cpflow.ev.notUploaded', bg: C.muted, fg: C.tSecondary, id: 'not-uploaded' });
  if (verified === 'yes') chips.push({ key: 'cpflow.ev.verified', bg: C.successBg, fg: C.successText, id: 'verified' });
  else if (verified === 'no') chips.push({ key: 'cpflow.ev.notVerified', bg: C.dangerBg, fg: C.dangerText, id: 'not-verified' });
  return (
    <View style={styles.evChips} testID={`${testID}-status`}>
      {chips.map(c => (
        <View key={c.id} style={[styles.evChip, { backgroundColor: c.bg }]} testID={`${testID}-${c.id}`}>
          <Text style={[styles.evChipText, { color: c.fg }]}>{t(c.key)}</Text>
        </View>
      ))}
    </View>
  );
}

/** 2026-12-04 (the product owner: "When I am capturing the evidence its preview is not there"): the photos taken, each with ×. */
function PhotoStrip({ photos, max, onRemove, testID }: { photos: PhotoInformation[]; max: number; onRemove: (p: PhotoInformation) => void; testID: string }) {
  const t = useT();
  if (photos.length === 0) return null;
  return (
    <View style={styles.strip} testID={`${testID}-photos`}>
      {photos.map((p, i) => (
        <View key={p.photoId} style={styles.thumb} testID={`${testID}-photo-${i}`}>
          {p.photo ? <Image source={{ uri: base64Uri(p.photo) }} style={StyleSheet.absoluteFill} resizeMode="cover" /> : <ZIcon name="image" size={20} color={C.tMuted} />}
          <Pressable style={styles.thumbRemove} onPress={() => onRemove(p)} hitSlop={8} accessibilityRole="button" accessibilityLabel={t('cpflow.removePhoto')} testID={`${testID}-photo-${i}-remove`}>
            <ZIcon name="close" size={12} color={C.tInverse} />
          </Pressable>
        </View>
      ))}
      <Text style={styles.stripCount}>{`${photos.length}/${max}`}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  flex: { flex: 1 },
  content: { padding: 16, paddingBottom: 24 },
  reqTitle: { fontSize: 13, fontWeight: '800', color: C.primaryText },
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
  error: { fontSize: 12, fontWeight: '600', color: C.danger, marginTop: 6 },
  section: { marginTop: 16, paddingTop: 14, borderTopWidth: 1, borderTopColor: C.divider },
  sectionNote: { fontSize: 11, fontWeight: '500', color: C.tMuted },
  evRow: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', gap: 8, marginTop: 10 },
  evBlock: { paddingVertical: 10 },
  evBlockDivider: { borderTopWidth: 1, borderTopColor: C.divider },
  strip: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 8, marginTop: 10 },
  thumb: { width: 64, height: 64, borderRadius: 10, overflow: 'hidden', backgroundColor: C.divider, alignItems: 'center', justifyContent: 'center' },
  thumbRemove: { position: 'absolute', top: 3, right: 3, width: 22, height: 22, borderRadius: 11, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center' },
  stripCount: { fontSize: 11, color: C.tMuted },
  evName: { flex: 1, minWidth: 120, fontSize: 13, fontWeight: '600', color: C.tPrimary },
  capturedChip: { flexDirection: 'row', alignItems: 'center', gap: 4, borderRadius: 11, backgroundColor: C.successBg, paddingHorizontal: 8, paddingVertical: 3 },
  capturedText: { fontSize: 11, fontWeight: '800', color: C.successText },
  captureButton: { flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 34, paddingHorizontal: 14, borderRadius: 10, backgroundColor: C.primaryText },
  captureText: { fontSize: 13, fontWeight: '700', color: C.tInverse },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', marginTop: 8, gap: 8 },
  bulletDot: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.primary, marginTop: 7 },
  bulletText: { flex: 1, fontSize: 13, color: C.tPrimary, lineHeight: 19 },
  bulletAdd: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 10 },
  bulletBox: { flex: 1, flexDirection: 'row', alignItems: 'center', minHeight: 40, borderRadius: 10, borderWidth: 1, borderColor: C.border, paddingLeft: 10, paddingRight: 4 },
  bulletInput: { flex: 1, minHeight: 38, fontSize: 13, color: C.tPrimary, paddingVertical: 6 },
  bulletVoice: { padding: 4 },
  evChips: { flexDirection: 'row', flexWrap: 'wrap', gap: 5, marginTop: 6 },
  evChip: { borderRadius: 11, paddingHorizontal: 8, paddingVertical: 3 },
  evChipText: { fontSize: 11, fontWeight: '800' },
  footer: { backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingTop: 10, paddingBottom: 14 },
  footerButtons: { flexDirection: 'row', gap: 10 },
  submit: { backgroundColor: C.success, borderColor: C.success },
});
