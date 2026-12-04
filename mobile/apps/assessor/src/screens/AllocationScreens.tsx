import React, { useRef, useState } from 'react';
import { Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isSuccess, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { submitAllocation } from '../flows/submissions';
import { openAssessment } from '../flows/login';
import type { AssessorDetails, ParametersDetails } from '../models';
import { Avatar, Badge, C, Card, HeroHeader, Page, SectionLabel, Sheet, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';

/** The assessor's role under the name (AssessorDetails.userType: 1 lead, 2 co-assessor). */
const roleOf = (a: AssessorDetails | undefined, t: T) => (a?.userType === '1' ? t('allocation.role.lead') : a?.userType === '2' ? t('allocation.role.co') : null);

/** AlertActivity: allocation pending (exclamation) or submitted (done). */
export function AlertScreen() {
  const app = useSa();
  const t = useT();
  const nav = useNavigation();
  const { params } = useRoute<{ allocationPending?: boolean }>();
  const pending = params.allocationPending === true;
  return (
    <Page testID="alert-screen">
      <HeroHeader title={t('alert.title')} subtitle={app.zedId} />
      <View style={styles.alertBox}>
        <View style={[styles.alertWell, { backgroundColor: pending ? C.warningBg : C.successBg }]}>
          <ZIcon name={pending ? 'info' : 'check'} size={40} color={pending ? C.warning : C.success} />
        </View>
        <Text style={styles.alertText} testID="alert-message">
          {pending ? t('alert.pending') : t('alert.submitted')}
        </Text>
        <ZButton
          title={t('alert.exit')}
          testID="alert-exit"
          style={styles.alertButton}
          // Redesign: back to the dashboard (the login page forwards a signed-in assessor there); the legacy closed the
          // app on "pending" (CLEAR_TASK + finish()), when one sign-in held one unit.
          onPress={() => nav.reset([{ name: 'Login' }])}
        />
      </View>
    </Page>
  );
}

/** AllocationActivity: the lead assessor allots each parameter to an assessor. */
export function AllocationScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const t = useT();
  const nav = useNavigation();
  const d = app.details!;
  /** 2026-12-02: the lead's new allocation before the opening meeting (preloaded with the current assessors). */
  const { params } = useRoute<{ reallocate?: boolean }>();
  const reallocate = params.reallocate === true;
  const [details, setDetails] = useState<ParametersDetails[]>(() =>
    (d.inputParameters ?? []).filter(Boolean).map(p => ({
      ...p,
      assigneeName: p.assigneeId ? p.assigneeName ?? (d.assessors ?? []).find(a => a?.assessorId === p.assigneeId)?.assessorName ?? null : null,
    })),
  );
  const [errors, setErrors] = useState<Set<number>>(new Set());
  const [showCounts, setShowCounts] = useState(true);
  /** 2026-12-02: the parameter whose assessor is being picked (a sheet of the team, not the plain Android list). */
  const [picking, setPicking] = useState<number | null>(null);
  const alertShown = useRef(false);
  const assessors = (d.assessors ?? []).filter(a => a?.assessorName != null && a.assessorId != null);

  if (!d.inputParameters) {
    ui.toast(t('allocation.inputMissing'));
    nav.reset([{ name: 'Login' }]);
    return null;
  }

  const assign = (index: number, name: string | null) => {
    setDetails(list =>
      list.map((p, i) =>
        i === index ? { ...p, assigneeName: name, assigneeId: name == null ? null : assessors.find(a => a.assessorName === name)?.assessorId ?? '' } : p,
      ),
    );
    if (name != null) setErrors(e => new Set([...e].filter(x => x !== index)));
  };

  const pick = (index: number) => setPicking(index);
  const choose = (name: string | null) => {
    if (picking != null) assign(picking, name);
    setPicking(null);
  };

  const validateData = (): boolean => {
    const missing = new Set<number>();
    details.forEach((p, i) => {
      if (!p.isExcemptedFromSa && p.assigneeName == null) missing.add(i);
    });
    setErrors(missing);
    if (missing.size > 0) {
      ui.showAlert(t('allocation.assignAll'));
      return false;
    }
    return true;
  };

  const callSubmitService = async () => {
    if (!(await isNetworkAvailable())) return ui.toast(t('allocation.noNetwork'), { long: true });
    ui.showLoading(t('allocation.pleaseWait'));
    let response = null;
    try {
      response = await submitAllocation(app, details);
    } catch {
      response = null;
    } finally {
      ui.hideLoading();
    }
    if (isSuccess(response) && reallocate) {
      // The details again from the server: the lead's own parameters as allocated now.
      const summary = app.assessments.find(a => a.zedId === app.zedId) ?? { zedId: app.zedId, certificationType: d.certificationType ?? '' };
      ui.showLoading(t('allocation.pleaseWait'));
      try {
        await openAssessment(app, summary as Parameters<typeof openAssessment>[1], true);
      } catch {
        // kept as it was; the next online open brings it
      } finally {
        ui.hideLoading();
      }
      ui.toast(t('allocation.reallocated'), { long: true });
      nav.pop();
    } else if (isSuccess(response)) {
      ui.toast(t('allocation.submitted'), { long: true });
      nav.reset([{ name: 'Alert' }]);
    } else {
      ui.toast(response?.errorMessage ? response.errorMessage : t('allocation.failedToSubmit'), { long: true });
    }
  };

  const submitData = () => {
    if (!validateData()) return;
    if (reallocate) {
      return ui.alert(
        t('allocation.reallocateConfirm.title'),
        t('allocation.reallocateConfirm.text'),
        [
          { text: t('common.cancel'), style: 'cancel' },
          { text: t('allocation.reallocateConfirm.button'), onPress: () => callSubmitService() },
        ],
        false,
      );
    }
    if (alertShown.current) {
      callSubmitService();
    } else {
      alertShown.current = true;
      ui.alert(
        null,
        t('allocation.reviewConfirm.text'),
        [
          { text: t('common.submit'), style: 'cancel', onPress: () => callSubmitService() },
          { text: t('allocation.reviewConfirm.review') },
        ],
        false,
      );
    }
  };

  const toAllocate = details.filter(p => !p.isExcemptedFromSa);
  const allocated = toAllocate.filter(p => p.assigneeName != null).length;
  const allDone = allocated === toAllocate.length;

  return (
    <Page testID="allocation">
      <HeroHeader title={t('allocation.title')} subtitle={app.zedId} onBack={nav.canGoBack() ? () => nav.pop() : undefined} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <Text style={styles.intro}>{t('allocation.intro')}</Text>

        <Card style={styles.counts}>
          <Pressable style={z.rowBetween} onPress={() => setShowCounts(s => !s)} testID="details-label">
            <SectionLabel label={t('allocation.detailsLabel')} style={styles.flatLabel} />
            <ZIcon name={showCounts ? 'chevron-down' : 'chevron-right'} size={18} color={C.tMuted} />
          </Pressable>
          {showCounts
            ? assessors.map(a => (
                <View key={a.assessorId!} style={styles.countRow}>
                  <Avatar name={a.assessorName!} size={26} />
                  <View style={styles.countName}>
                    <Text style={styles.name}>{a.assessorName}</Text>
                    {roleOf(a, t) ? <Text style={styles.role}>{roleOf(a, t)}</Text> : null}
                  </View>
                  <Text style={styles.countValue} testID={`count-${a.assessorId}`}>
                    {details.filter(p => p.assigneeId != null && p.assigneeId === a.assessorId).length}
                  </Text>
                </View>
              ))
            : null}
        </Card>

        <SectionLabel label={t('allocation.parametersLabel')} />
        {details.map((p, i) => {
          const assignee = p.assigneeName != null ? assessors.find(a => a.assessorId === p.assigneeId) : undefined;
          const error = errors.has(i);
          return (
            <Card key={`${p.parameterId}-${i}`} style={error ? styles.cardError : undefined}>
              <View style={styles.paramHead}>
                <Text style={[styles.paramName, error && { color: C.danger }]} testID={`param-${i}-name`}>
                  {p.parameterName}
                  {error ? '  (!)' : ''}
                </Text>
                {p.isExcemptedFromSa ? <Badge label={t('allocation.exempted')} tone="danger" small /> : null}
              </View>
              <Pressable
                style={[styles.select, p.assigneeName != null && styles.selectOn, p.isExcemptedFromSa && styles.selectOff]}
                disabled={p.isExcemptedFromSa}
                onPress={() => pick(i)}
                testID={`param-${i}-assignee`}>
                {p.assigneeName != null ? (
                  <>
                    <Avatar name={p.assigneeName} size={22} />
                    <View style={styles.selectText}>
                      <Text style={styles.name}>{p.assigneeName}</Text>
                      {roleOf(assignee, t) ? <Text style={styles.role}>{roleOf(assignee, t)}</Text> : null}
                    </View>
                  </>
                ) : (
                  <>
                    <View style={styles.userWell}>
                      <ZIcon name="user" size={12} color={C.tMuted} />
                    </View>
                    <Text style={[styles.selectText, styles.placeholder]}>{t('allocation.selectAssessor')}</Text>
                  </>
                )}
                <ZIcon name="chevron-down" size={18} color={C.tMuted} />
              </Pressable>
            </Card>
          );
        })}

        <ZButton title={t('allocation.save')} onPress={submitData} style={styles.save} testID="submit-allocation" />
        <Text style={[styles.hint, allDone && styles.hintDone]} testID="allocation-hint">
          {allDone ? t('allocation.hint.done', { Allocated: allocated, Total: toAllocate.length }) : t('allocation.hint.pending')}
        </Text>
      </ZScroll>
      {picking != null && details[picking] ? (
        <AssessorSheet parameter={details[picking]!.parameterName ?? ''} assessors={assessors} selectedId={details[picking]!.assigneeId ?? null} onChoose={choose} onClose={() => setPicking(null)} />
      ) : null}
    </Page>
  );
}

/** The team to assign a parameter to: initials, name and role, a tick on the current one; Clear selection when assigned. */
function AssessorSheet({
  parameter,
  assessors,
  selectedId,
  onChoose,
  onClose,
}: {
  parameter: string;
  assessors: AssessorDetails[];
  selectedId: string | null;
  onChoose: (name: string | null) => void;
  onClose: () => void;
}) {
  const t = useT();
  return (
    <Modal transparent animationType="fade" onRequestClose={onClose} visible>
      <Sheet title={t('allocation.sheet.title')} onClose={onClose} testID="assessor-sheet">
        <Text style={[z.sub, { marginTop: -6, marginBottom: 10 }]} testID="assessor-sheet-parameter">
          {parameter}
        </Text>
        <ScrollView style={{ maxHeight: 360 }}>
          {assessors.map((a, i) => {
            const on = a.assessorId === selectedId;
            return (
              <Pressable
                key={`${a.assessorId}-${i}`}
                style={[styles.option, on && styles.optionOn, i === assessors.length - 1 && { marginBottom: 0 }]}
                onPress={() => onChoose(a.assessorName!)}
                testID={`assessor-option-${i}`}
                accessibilityRole="button"
                accessibilityState={{ selected: on }}>
                <Avatar name={a.assessorName!} size={36} />
                <View style={styles.optionText}>
                  <Text style={styles.optionName}>{a.assessorName}</Text>
                  {roleOf(a, t) ? <Text style={styles.role}>{roleOf(a, t)}</Text> : null}
                </View>
                {on ? <ZIcon name="check" size={20} color={C.primaryText} /> : null}
              </Pressable>
            );
          })}
        </ScrollView>
        {selectedId != null ? (
          <Pressable style={styles.clear} onPress={() => onChoose(null)} testID="assessor-clear">
            <Text style={styles.clearText}>{t('allocation.sheet.clear')}</Text>
          </Pressable>
        ) : null}
      </Sheet>
    </Modal>
  );
}

const styles = StyleSheet.create({
  option: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10, paddingHorizontal: 12, borderRadius: 12, borderWidth: 1, borderColor: C.divider, marginBottom: 8 },
  optionOn: { borderColor: C.primaryEdge, backgroundColor: C.primaryBg },
  optionText: { flex: 1, marginLeft: 12 },
  optionName: { fontSize: 15, fontWeight: '700', color: C.tPrimary },
  clear: { marginTop: 12, alignItems: 'center', paddingVertical: 10 },
  clearText: { fontSize: 14, fontWeight: '700', color: C.danger },
  alertBox: { flex: 1, padding: 24, justifyContent: 'center', alignItems: 'center' },
  alertWell: { width: 88, height: 88, borderRadius: 44, alignItems: 'center', justifyContent: 'center' },
  alertText: { textAlign: 'center', fontSize: 16, fontWeight: '600', color: C.tPrimary, marginVertical: 20 },
  alertButton: { alignSelf: 'stretch' },
  intro: { fontSize: 13, color: C.tSecondary, marginBottom: 14, lineHeight: 18 },
  counts: { paddingVertical: 8 },
  flatLabel: { marginTop: 0, marginBottom: 0 },
  countRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 6 },
  countName: { flex: 1, marginLeft: 10 },
  countValue: { fontSize: 15, fontWeight: '700', color: C.tPrimary },
  cardError: { borderWidth: 1, borderColor: C.danger },
  paramHead: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 10 },
  paramName: { flex: 1, fontSize: 14, fontWeight: '600', color: C.tPrimary, marginRight: 8 },
  select: { flexDirection: 'row', alignItems: 'center', minHeight: 44, borderRadius: 10, borderWidth: 1, borderColor: C.border, backgroundColor: C.surface, paddingHorizontal: 10 },
  selectOn: { backgroundColor: C.primaryBg, borderColor: C.primaryBg },
  selectOff: { opacity: 0.5 },
  selectText: { flex: 1, marginLeft: 10 },
  userWell: { width: 22, height: 22, borderRadius: 11, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  placeholder: { fontSize: 13, color: C.tMuted },
  name: { fontSize: 13, fontWeight: '600', color: C.tPrimary },
  role: { fontSize: 11, color: C.tSecondary },
  save: { minHeight: 52, borderRadius: 12, marginTop: 4 },
  hint: { fontSize: 11, color: C.tMuted, textAlign: 'center', marginTop: 10 },
  hintDone: { color: C.success, fontWeight: '600' },
});
