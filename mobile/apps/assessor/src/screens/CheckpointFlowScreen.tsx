import React, { useEffect, useMemo, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { useBackHandler, useNavigation, useRoute, useUi, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { actionsFor, checkpointOptions, checkpointProblem, conformanceOf, initialAnswers, PARTIAL, requirementCode, requirementResult, type RequirementState } from '../checkpoints';
import { bulletsOf, bulletText, checksForRequest, initialChecks, listedOf, listedProblem, MAX_EVIDENCE_PHOTOS, type EvidenceCheck } from '../listedEvidence';
import { COMPLETED, IN_PROGRESS, NO, YES, parameterNo, type CheckpointAnswer, type ListedEvidence, type Option, type PhotoInformation, type RequirementDetails } from '../models';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { Badge, C, Card, HeroHeader, Page, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import { TickBox } from './ParametersScreens';

/** The remarks' limit (each checkpoint's points, joined as "• point" lines). */
const REMARKS_MAX = 500;
/** The requirement's remarks the server keeps (CheckpointAnswers.MaxRequirementRemarks). */
const REQUIREMENT_REMARKS_MAX = 2000;

const ANSWER_FILL: Record<string, string> = { [YES]: C.success, [PARTIAL]: C.warning, [NO]: C.danger };
const ANSWER_LABEL: Record<string, string> = { [YES]: 'checkpoint.answer.yes', [PARTIAL]: 'checkpoint.answer.partial', [NO]: 'checkpoint.answer.no' };
const STATE_TONE: Record<RequirementState, { bg: string; fg: string; label: string }> = {
  conforms: { bg: C.successBg, fg: C.successText, label: 'checklist.conforms' },
  inProgress: { bg: C.warningBg, fg: C.warningText, label: 'checklist.inProgress' },
  nc: { bg: C.dangerBg, fg: C.dangerText, label: 'checklist.nc' },
  pending: { bg: C.muted, fg: C.tSecondary, label: 'checklist.pending' },
};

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
  const insets = useSafeAreaInsets();
  const { params } = useRoute<{ parameterId?: string | null; requirementId?: string; onResult?: () => void }>();
  const parameter = useMemo(
    () => (app.details?.allottedParameters ?? []).find(p => p?.parameterId != null && p.parameterId === params.parameterId) ?? null,
    [app.details, params.parameterId],
  );
  const reqIndex = (parameter?.requirements ?? []).findIndex(q => q?.id === params.requirementId);
  const question = reqIndex >= 0 ? parameter!.requirements![reqIndex]! : null;
  const options = useMemo(() => (question ? checkpointOptions(question) : []), [question]);
  const listed = useMemo(() => (question ? listedOf(question) : []), [question]);
  const [answers, setAnswers] = useState<CheckpointAnswer[]>(() => (question ? initialAnswers(question) : []));
  const [added, setAdded] = useState<PhotoInformation[]>([]);
  const [checks, setChecks] = useState<EvidenceCheck[]>([]);
  const [step, setStep] = useState(() => {
    const first = (question ? initialAnswers(question) : []).findIndex(a => !a.answer);
    return first >= 0 ? first : 0;
  });
  const [errors, setErrors] = useState<StepErrors>({});
  const [point, setPoint] = useState('');

  // The requirement's photos, read from EvidenceData when their image is not in the parameter; the listed evidences' answers.
  useEffect(() => {
    if (!question) return;
    (async () => {
      const list: PhotoInformation[] = [];
      for (const p of question.addedEvidences ?? []) {
        if (!p) continue;
        const full = !p.photo ? await app.store.evidence(app.userId, p.evidenceId) : p;
        if (full) list.push(full);
      }
      setAdded(list);
      setChecks(initialChecks(question, list));
    })();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  useBackHandler(() => {
    leave();
    return true;
  });

  if (!parameter || !question || options.length === 0) {
    return (
      <Page>
        <HeroHeader title={parameter?.parameterName ?? ''} subtitle={app.zedId} onBack={() => nav.pop()} />
      </Page>
    );
  }

  const code = requirementCode(parameterNo(parameter), reqIndex);
  const count = options.length;
  const option = options[step]!;
  const cp = option.checkpoint!;
  const answer = answers[step]!;
  const last = step === count - 1;
  const linked = (o: Option) => listed.filter(e => (e.checkpoint ?? '').trim() !== '' && (e.checkpoint ?? '').trim() === (o.code ?? '').trim());
  const unlinked = listed.filter(e => !(e.checkpoint ?? '').trim());
  const result = requirementResult(answers, t);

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
    if (added.length >= 5) return;
    const choice = await ui.pickItem(t('questions.addEvidence.title'), [t('questions.addEvidence.addNew'), t('questions.addEvidence.pick')]);
    if (choice == null) return;
    nav.push('NewEvidence', {
      pickEvidence: choice === 1,
      onResult: async (evidenceId: string | null) => {
        if (!evidenceId) return ui.showAlert(t('questions.addEvidenceFailed'));
        const info = await app.store.evidence(app.userId, evidenceId);
        if (!info) return ui.showAlert(t('questions.addEvidenceFailed'));
        setAdded(list => [...list, info]);
        setErrors(x => ({ ...x, evidence: undefined }));
      },
    });
  };

  /** The problems of one checkpoint (an answer; Yes: its evidence; Partial / No: an action point when the Admin gave some; remarks). */
  const problemsOf = (k: number, list: CheckpointAnswer[]): StepErrors => {
    const o = options[k]!;
    const c = o.checkpoint!;
    const a = list[k]!;
    const out: StepErrors = {};
    if (!a.answer) out.answer = t('cpflow.error.answer');
    if (a.answer === YES) {
      const missing = linked(o).find(e => photosOf(e).length === 0) ?? (k === count - 1 && list.every(x => x.answer === YES) ? unlinked.find(e => photosOf(e).length === 0) : undefined);
      if (missing) out.evidence = t('cpflow.error.evidence', { Evidence: missing.name });
      else if (listed.length === 0 && added.length === 0) out.evidence = t('cpflow.error.photo');
      const name = t('checkpoint.problem.name', { Code: o.code ?? '' });
      const mandatory = c.evidences.filter(e => e.mandatory);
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
      const o = options.find(x => (x.code ?? '').trim() === (e.checkpoint ?? '').trim());
      const no = !!o && answers[options.indexOf(o)]?.answer === NO;
      return c.photoIds.length > 0 && !no ? { id: e.id, available: 'Yes', photoIds: c.photoIds } : { id: e.id, available: 'No', photoIds: [] };
    });

  /** The photo references kept in the parameter (the image is read from EvidenceData by id, as before). */
  const references = (kept: EvidenceCheck[]) => {
    const list = listed.length > 0 ? added.filter(p => kept.some(c => c.available === 'Yes' && c.photoIds.includes(p.photoId))) : added;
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
    return persist({ ...question, checkpointAnswers: answers, addedEvidences: references(kept), evidenceChecks: checksForRequest(kept) }, false);
  };

  const leave = () => {
    if (answers.some((a, i) => a.answer !== initialAnswers(question)[i]?.answer || a.remarks !== initialAnswers(question)[i]?.remarks)) saveDraft();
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

  const submitRequirement = async () => {
    for (let k = 0; k < count; k++) {
      const problems = problemsOf(k, answers);
      if (Object.keys(problems).length > 0) {
        setStep(k);
        setErrors(problems);
        return;
      }
    }
    // The server's rules once more (the same wording as it answers).
    const decided = conformanceOf(answers)!;
    const kept = finalChecks();
    const problem = checkpointProblem(question, answers, t) ?? (listed.length > 0 ? listedProblem(question, kept, added, answers, decided, t) : null);
    if (problem) return ui.snackbar(problem);
    const all = answers.flatMap(a => bulletsOf(a.remarks));
    const comments = bulletText(all);
    await persist(
      {
        ...question,
        conformance: decided,
        comments: comments.length <= REQUIREMENT_REMARKS_MAX ? comments : '',
        checkpointAnswers: answers,
        addedEvidences: references(kept),
        evidenceChecks: checksForRequest(kept),
        reviewNeeded: false,
      },
      true,
    );
    params.onResult?.();
    nav.pop();
  };

  const evidenceShown = answer.answer === YES || answer.answer === PARTIAL;
  const evidenceHere = [...linked(option), ...(last ? unlinked : [])];
  const evidenceRequired = answer.answer === YES;
  const tone = STATE_TONE[result.state];

  return (
    <Page testID="checkpoint-flow">
      <HeroHeader title={t('cpflow.header', { Parameter: parameter.parameterName ?? '', Code: code })} subtitle={t('cpflow.stepOf', { Number: step + 1, Total: count })} onBack={leave} />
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

          {evidenceShown && (evidenceHere.length > 0 || listed.length === 0) ? (
            <View style={styles.section} testID="cp-evidence">
              <View style={z.rowBetween}>
                <Text style={styles.caps}>
                  {t('cpflow.evidence')}
                  {evidenceRequired ? <Text style={styles.star}> *</Text> : null}
                </Text>
                <Text style={styles.sectionNote}>{evidenceRequired ? t('cpflow.evidenceRequired') : t('cpflow.evidenceOptional')}</Text>
              </View>
              {listed.length > 0 ? (
                evidenceHere.map(e => {
                  const n = photosOf(e).length;
                  return (
                    <View key={e.id} style={styles.evRow} testID={`cp-ev-${e.id}`}>
                      <Text style={styles.evName}>{e.name}</Text>
                      {n > 0 ? (
                        <View style={styles.capturedChip} testID={`cp-ev-${e.id}-captured`}>
                          <ZIcon name="check" size={12} color={C.successText} strokeWidth={2.4} />
                          <Text style={styles.capturedText}>{n > 1 ? `${t('cpflow.captured')} · ${n}` : t('cpflow.captured')}</Text>
                        </View>
                      ) : null}
                      {n < MAX_EVIDENCE_PHOTOS ? (
                        <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={() => capture(e)} accessibilityRole="button" testID={`cp-ev-${e.id}-capture`}>
                          <ZIcon name="camera" size={14} color={C.tInverse} />
                          <Text style={styles.captureText}>{t('cpflow.capture')}</Text>
                        </Pressable>
                      ) : null}
                    </View>
                  );
                })
              ) : (
                <View style={styles.evRow} testID="cp-ev-free">
                  <Text style={styles.evName}>{t('questions.evidence.label', { Count: added.length, Max: 5 })}</Text>
                  {added.length > 0 ? (
                    <View style={styles.capturedChip}>
                      <ZIcon name="check" size={12} color={C.successText} strokeWidth={2.4} />
                      <Text style={styles.capturedText}>{t('cpflow.captured')}</Text>
                    </View>
                  ) : null}
                  {added.length < 5 ? (
                    <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={captureFree} accessibilityRole="button" testID="cp-ev-free-capture">
                      <ZIcon name="camera" size={14} color={C.tInverse} />
                      <Text style={styles.captureText}>{t('cpflow.capture')}</Text>
                    </Pressable>
                  ) : null}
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
              <ZButton title={t('cpflow.addPoint')} small variant="outline" onPress={addPoint} testID="cp-remark-add" />
            </View>
            {errors.remarks ? <Text style={styles.error}>{errors.remarks}</Text> : null}
          </View>
        </Card>
      </ZScroll>
      {/* 2026-12-03: clear of the phone's navigation bar (Submit requirement was half hidden behind it). */}
      <View style={[styles.footer, { paddingBottom: Math.max(insets.bottom, 0) + 14 }]}>
        {last ? (
          <View style={styles.result} testID="cp-result">
            <Text style={styles.resultLabel}>{t('cpflow.result')}</Text>
            <View style={[styles.resultChip, { backgroundColor: tone.bg }]}>
              <Text style={[styles.resultChipText, { color: tone.fg }]} testID="cp-result-state">
                {t(tone.label)}
              </Text>
            </View>
            <Text style={styles.resultReason} testID="cp-result-reason">
              {result.reason}
            </Text>
          </View>
        ) : null}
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
  evName: { flex: 1, minWidth: 120, fontSize: 13, fontWeight: '600', color: C.tPrimary },
  capturedChip: { flexDirection: 'row', alignItems: 'center', gap: 4, borderRadius: 11, backgroundColor: C.successBg, paddingHorizontal: 8, paddingVertical: 3 },
  capturedText: { fontSize: 11, fontWeight: '800', color: C.successText },
  captureButton: { flexDirection: 'row', alignItems: 'center', gap: 6, minHeight: 34, paddingHorizontal: 14, borderRadius: 10, backgroundColor: C.primaryText },
  captureText: { fontSize: 13, fontWeight: '700', color: C.tInverse },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', marginTop: 8, gap: 8 },
  bulletDot: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.primary, marginTop: 7 },
  bulletText: { flex: 1, fontSize: 13, color: C.tPrimary, lineHeight: 19 },
  bulletAdd: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 10 },
  bulletInput: { flex: 1, minHeight: 40, borderRadius: 10, borderWidth: 1, borderColor: C.border, paddingHorizontal: 10, fontSize: 13, color: C.tPrimary },
  footer: { backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingTop: 10, paddingBottom: 14 },
  footerButtons: { flexDirection: 'row', gap: 10 },
  submit: { backgroundColor: C.success, borderColor: C.success },
  result: { flexDirection: 'row', alignItems: 'center', flexWrap: 'wrap', gap: 6, marginBottom: 10 },
  resultLabel: { fontSize: 12, fontWeight: '700', color: C.tSecondary },
  resultChip: { borderRadius: 11, paddingHorizontal: 8, paddingVertical: 3 },
  resultChipText: { fontSize: 11, fontWeight: '800' },
  resultReason: { flexBasis: '100%', fontSize: 12, color: C.tSecondary },
});
