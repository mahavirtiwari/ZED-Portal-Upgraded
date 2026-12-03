import React, { useRef, useState } from 'react';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { BackHandler, Modal, Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isSuccess, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { submitAllocation } from '../flows/submissions';
import { parameterNo, type AssessorDetails, type ParametersDetails } from '../models';
import { milestoneLabel } from '../portfolio';
import { Avatar, Badge, C, Card, HeroHeader, Page, SectionLabel, z, ZButton, ZIcon, ZScroll } from '../ui/zed';

/** The consultant's role under the name (AssessorDetails.userType: 1 lead, 2 co-consultant). */
const roleOf = (t: T, a: AssessorDetails | undefined) => (a?.userType === '1' ? t('portfolio.role.lead') : a?.userType === '2' ? t('portfolio.role.co') : null);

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
          // Opened with CLEAR_TASK: finish() on "pending" closed the app.
          onPress={() => (pending ? BackHandler.exitApp() : nav.reset([{ name: 'Login' }]))}
        />
      </View>
    </Page>
  );
}

/** The design's short role on the pills: "Lead" / "Co" (compared below; shown through `shortRoleText`). */
const shortRole = (a: AssessorDetails | undefined) => (a?.userType === '1' ? 'Lead' : 'Co');
const shortRoleText = (t: T, a: AssessorDetails | undefined) => (shortRole(a) === 'Lead' ? t('allocation.pill.lead') : t('allocation.pill.co'));

/**
 * AllocationActivity: the lead consultant allots each parameter to a consultant. 2026-12-01 (the approved designs,
 * "02 Parameter Allocation"): the two-day rule, the team (lead and co with their IDs), the parameter split with a Lead / Co
 * pill per row, the assignee picker (02b), the allocation preview once something is allotted (02c), Reset and Save
 * Allocation. The design groups the parameters ("Quality & Manufacturing · Parameters 1 – 9"); the server allots each
 * parameter on its own and sends no groups, so every split row is one real parameter, numbered as it comes.
 */
export function AllocationScreen() {
  const app = useSa();
  const insets = useSafeAreaInsets();
  const t = useT();
  const ui = useUi();
  const nav = useNavigation();
  const d = app.details!;
  const [details, setDetails] = useState<ParametersDetails[]>(() => (d.inputParameters ?? []).filter(Boolean).map(p => ({ ...p })));
  const [errors, setErrors] = useState<Set<number>>(new Set());
  const [picking, setPicking] = useState<number | null>(null);
  const alertShown = useRef(false);
  const assessors = (d.assessors ?? []).filter(a => a?.assessorName != null && a.assessorId != null);

  if (!d.inputParameters) {
    ui.toast(t('allocation.inputMissing'));
    nav.reset([{ name: 'Login' }]);
    return null;
  }

  /** The pill of a team member: "Lead" / "Co", with the initials when two share the role. */
  const pillOf = (a: AssessorDetails | undefined) => {
    if (!a) return '';
    const role = shortRole(a);
    const shared = assessors.filter(x => shortRole(x) === role).length > 1;
    return shared ? t('allocation.pill.shared', { Role: shortRoleText(t, a), Initials: initialsOf(a.assessorName ?? '') }) : shortRoleText(t, a);
  };
  /** Requirements of a parameter, when the server has sent them (the allotted copy). */
  const requirementsOf = (p: ParametersDetails) =>
    (d.allottedParameters ?? []).find(x => x?.parameterId != null && x.parameterId === p.parameterId)?.requirements?.length ?? 0;

  const assign = (index: number, id: string | null) => {
    const a = id == null ? undefined : assessors.find(x => x.assessorId === id);
    setDetails(list => list.map((p, i) => (i === index ? { ...p, assigneeName: a?.assessorName ?? null, assigneeId: a?.assessorId ?? null } : p)));
    if (a) setErrors(e => new Set([...e].filter(x => x !== index)));
  };

  const reset = () => {
    setDetails(list => list.map(p => (p.isExcemptedFromSa ? p : { ...p, assigneeName: null, assigneeId: null })));
    setErrors(new Set());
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
    if (!(await isNetworkAvailable())) return ui.toast(t('allocation.networkUnavailable'), { long: true });
    ui.showLoading(t('allocation.pleaseWait'));
    let response = null;
    try {
      response = await submitAllocation(app, details);
    } catch {
      response = null;
    } finally {
      ui.hideLoading();
    }
    if (isSuccess(response)) {
      ui.toast(t('allocation.submitted'), { long: true });
      nav.reset([{ name: 'Alert' }]);
    } else {
      ui.toast(response?.errorMessage ? response.errorMessage : t('allocation.failed'), { long: true });
    }
  };

  const submitData = () => {
    if (!validateData()) return;
    if (alertShown.current) {
      callSubmitService();
    } else {
      alertShown.current = true;
      ui.alert(
        null,
        t('allocation.review.message'),
        [
          { text: t('common.submit'), style: 'cancel', onPress: () => callSubmitService() },
          { text: t('allocation.review.reviewButton') },
        ],
        false,
      );
    }
  };

  const toAllocate = details.filter(p => !p.isExcemptedFromSa);
  const allocated = toAllocate.filter(p => p.assigneeName != null).length;
  const unit = d.companyProfile?.msmeName ?? app.zedId;
  const picked = picking == null ? null : details[picking];

  return (
    <Page testID="allocation">
      <HeroHeader title={t('allocation.title')} subtitle={`${unit} · ${milestoneLabel(d.milestone, t)}`} onBack={nav.canGoBack() ? () => nav.pop() : undefined} />
      <ZScroll contentContainerStyle={z.screenPad}>
        <View style={styles.rule} testID="two-day-rule">
          <ZIcon name="users" size={20} color={C.warning} />
          <View style={styles.ruleText}>
            <Text style={styles.ruleTitle}>{t('allocation.twoDayRule.title')}</Text>
            <Text style={styles.ruleBody}>{t('allocation.twoDayRule.text')}</Text>
          </View>
        </View>

        <SectionLabel label={t('allocation.team.label')} />
        {assessors.map(a => (
          <View key={a.assessorId!} style={styles.row} testID={`team-${a.assessorId}`}>
            <View style={styles.initial}>
              <Text style={styles.initialText}>{(a.assessorName ?? '?').trim().charAt(0).toUpperCase()}</Text>
            </View>
            <View style={styles.rowText}>
              <Text style={styles.name}>{a.assessorName}</Text>
              <Text style={styles.sub}>{a.assessorId === app.saId ? t('allocation.team.you', { Id: a.assessorId }) : `${a.assessorId} · ${roleOf(t, a) ?? ''}`}</Text>
            </View>
            <Pill label={pillOf(a)} kind={kindOf(a)} />
          </View>
        ))}

        <SectionLabel
          label={t('allocation.split.label')}
          right={
            <Text style={styles.splitCount} testID="split-count">
              {t('allocation.split.count', { Allocated: allocated, Total: toAllocate.length })}
            </Text>
          }
        />
        {details.map((p, i) => {
          const assignee = p.assigneeId != null ? assessors.find(a => a.assessorId === p.assigneeId) : undefined;
          const error = errors.has(i);
          const reqs = requirementsOf(p);
          return (
            <Pressable
              key={`${p.parameterId}-${i}`}
              style={({ pressed }) => [styles.row, error && styles.rowError, p.isExcemptedFromSa && styles.rowOff, pressed && { opacity: 0.85 }]}
              disabled={p.isExcemptedFromSa}
              onPress={() => setPicking(i)}
              accessibilityRole="button"
              testID={`param-${i}-assignee`}>
              <View style={styles.rowText}>
                <Text style={[styles.paramName, error && { color: C.danger }]} testID={`param-${i}-name`}>
                  {p.parameterName ?? ''}
                </Text>
                <Text style={styles.sub}>
                  {[
                    t('allocation.split.parameter', { No: parameterNo(p) || i + 1 }),
                    reqs ? t(reqs === 1 ? 'allocation.split.requirements.one' : 'allocation.split.requirements.other', { Count: reqs }) : null,
                    assignee ? assignee.assessorName : null,
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </Text>
                {error ? <Text style={styles.errorText}>{t('allocation.split.missing')}</Text> : null}
              </View>
              {p.isExcemptedFromSa ? (
                <Badge label={t('allocation.split.exempted')} tone="danger" small />
              ) : assignee ? (
                <Pill label={pillOf(assignee)} kind={kindOf(assignee)} testID={`param-${i}-pill`} />
              ) : (
                <Pill label={t('allocation.pill.assign')} kind={error ? 'missing' : 'assign'} testID={`param-${i}-pill`} />
              )}
            </Pressable>
          );
        })}

        {allocated > 0 ? (
          <>
            <SectionLabel label={t('allocation.preview.label')} />
            <Card style={styles.counts}>
              {assessors.map((a, i) => {
                // 2026-12-03: the parameters by their number on screen (their "Shown as", else their code), not the list position.
                const mine = details
                  .map((p, n) => (p.assigneeId != null && p.assigneeId === a.assessorId ? parameterNo(p) || String(n + 1) : ''))
                  .filter(n => n !== '');
                return (
                  <View key={a.assessorId!} style={[styles.countRow, i > 0 && styles.countDivider]}>
                    <Avatar name={a.assessorName!} size={32} />
                    <View style={styles.rowText}>
                      <Text style={styles.name}>{a.assessorName}</Text>
                      <Text style={styles.sub}>{[roleOf(t, a), mine.length ? t('allocation.preview.parameters', { Numbers: mine.join(', ') }) : null].filter(Boolean).join(' · ')}</Text>
                    </View>
                    <Text style={styles.countValue} testID={`count-${a.assessorId}`}>
                      {t(mine.length === 1 ? 'allocation.preview.count.one' : 'allocation.preview.count.other', { Count: mine.length })}
                    </Text>
                  </View>
                );
              })}
              <View style={[z.rowBetween, styles.total]}>
                <Text style={styles.totalLabel}>{t('allocation.preview.totalLabel')}</Text>
                <Text style={styles.totalValue} testID="allocation-total">
                  {t('allocation.preview.total', { Allocated: allocated, Total: toAllocate.length })}
                </Text>
              </View>
            </Card>
          </>
        ) : null}
      </ZScroll>
      {/* 2026-12-03: clear of the phone's navigation bar (buttons were half hidden behind it). */}
      <View style={[styles.bar, { paddingBottom: 12 + insets.bottom }]}>
        <ZButton title={t('allocation.reset')} variant="outline" onPress={reset} disabled={allocated === 0} style={styles.barButton} testID="reset-allocation" />
        <ZButton
          title={t('allocation.save')}
          onPress={submitData}
          disabled={toAllocate.length > 0 && allocated === 0}
          style={styles.barButton}
          testID="submit-allocation"
        />
      </View>
      {picked && picking != null ? (
        <AssigneePicker
          title={t('allocation.picker.title', { No: picking + 1 })}
          subtitle={[picked.parameterName, requirementsOf(picked) ? t('allocation.picker.requirements', { Count: requirementsOf(picked) }) : null].filter(Boolean).join(' · ')}
          team={assessors}
          current={picked.assigneeId ?? null}
          onClose={() => setPicking(null)}
          onAssign={id => {
            assign(picking, id);
            setPicking(null);
          }}
        />
      ) : null}
    </Page>
  );
}

const initialsOf = (name: string) =>
  name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map(p => p[0]!.toUpperCase())
    .join('');

/** The design's pills: Lead (app colour tint), Co (grey), an empty "Assign" (red once Save found it missing). */
type PillKind = 'lead' | 'co' | 'assign' | 'missing';
const kindOf = (a: AssessorDetails): PillKind => (shortRole(a) === 'Lead' ? 'lead' : 'co');

function Pill({ label, kind, testID }: { label: string; kind: PillKind; testID?: string }) {
  return (
    <View style={[styles.pill, PILLS[kind].box]} testID={testID}>
      <Text style={[styles.pillText, PILLS[kind].text]}>{label}</Text>
    </View>
  );
}

/** 02b: the bottom sheet that assigns a parameter to one of the scheduled team. */
function AssigneePicker({
  title,
  subtitle,
  team,
  current,
  onClose,
  onAssign,
}: {
  title: string;
  subtitle: string;
  team: AssessorDetails[];
  current: string | null;
  onClose: () => void;
  onAssign: (id: string | null) => void;
}) {
  const t = useT();
  const [choice, setChoice] = useState<string | null>(current);
  return (
    <Modal transparent animationType="slide" onRequestClose={onClose} visible>
      <View style={styles.backdrop} testID="assignee-picker">
        <Pressable style={styles.backdropTap} onPress={onClose} accessibilityLabel={t('common.close')} />
        <View style={styles.sheet}>
          <View style={styles.handle} />
          <View style={styles.sheetHead}>
            <View style={styles.rowText}>
              <Text style={styles.sheetTitle}>{title}</Text>
              {subtitle ? <Text style={styles.sub}>{subtitle}</Text> : null}
            </View>
            <Pressable style={styles.close} onPress={onClose} hitSlop={8} accessibilityLabel={t('common.close')} testID="picker-close">
              <ZIcon name="close" size={18} color={C.tSecondary} />
            </Pressable>
          </View>
          <SectionLabel label={t('allocation.picker.team')} />
          {team.map(a => {
            const on = choice === a.assessorId;
            return (
              <Pressable
                key={a.assessorId!}
                style={[styles.option, on && styles.optionOn]}
                // Tapping the chosen one again leaves the parameter unassigned (the old "Select").
                onPress={() => setChoice(on ? null : a.assessorId!)}
                accessibilityRole="radio"
                accessibilityState={{ checked: on }}
                testID={`pick-${a.assessorId}`}>
                <Avatar name={a.assessorName!} size={36} />
                <View style={styles.rowText}>
                  <Text style={styles.name}>{a.assessorName}</Text>
                  <Text style={styles.sub}>{roleOf(t, a) ?? ''}</Text>
                </View>
                <View style={[styles.radio, on && styles.radioOn]}>{on ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.6} /> : null}</View>
              </Pressable>
            );
          })}
          <View style={styles.sheetButtons}>
            <ZButton title={t('common.cancel')} variant="ghost" onPress={onClose} style={styles.barButton} testID="picker-cancel" />
            <ZButton title={t('allocation.picker.assign')} onPress={() => onAssign(choice)} style={styles.barButton} testID="picker-assign" />
          </View>
        </View>
      </View>
    </Modal>
  );
}

const styles = StyleSheet.create({
  alertBox: { flex: 1, padding: 24, justifyContent: 'center', alignItems: 'center' },
  alertWell: { width: 88, height: 88, borderRadius: 44, alignItems: 'center', justifyContent: 'center' },
  alertText: { textAlign: 'center', fontSize: 16, fontWeight: '600', color: C.tPrimary, marginVertical: 20 },
  alertButton: { alignSelf: 'stretch' },
  rule: { flexDirection: 'row', alignItems: 'flex-start', backgroundColor: C.warningBg, borderRadius: 12, padding: 14, marginBottom: 4 },
  ruleText: { flex: 1, marginLeft: 12 },
  ruleTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  ruleBody: { fontSize: 12, color: C.warningText, marginTop: 2, lineHeight: 17 },
  row: { flexDirection: 'row', alignItems: 'center', minHeight: 60, backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, paddingHorizontal: 14, paddingVertical: 10, marginBottom: 8 },
  rowError: { borderColor: C.danger },
  rowOff: { opacity: 0.6 },
  rowText: { flex: 1, marginHorizontal: 12, marginLeft: 0 },
  initial: { width: 40, height: 40, borderRadius: 20, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  initialText: { fontSize: 15, fontWeight: '700', color: C.primaryDark },
  name: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  sub: { fontSize: 12, color: C.tMuted, marginTop: 2 },
  paramName: { fontSize: 14, fontWeight: '600', color: C.tPrimary },
  errorText: { fontSize: 11, fontWeight: '600', color: C.danger, marginTop: 2 },
  splitCount: { fontSize: 12, fontWeight: '600', color: C.tMuted },
  pill: { minHeight: 24, borderRadius: 12, paddingHorizontal: 12, paddingVertical: 3, alignItems: 'center', justifyContent: 'center' },
  pillText: { fontSize: 12, fontWeight: '700' },
  counts: { paddingVertical: 4 },
  countRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10, gap: 12 },
  countDivider: { borderTopColor: C.divider, borderTopWidth: 1 },
  countValue: { fontSize: 13, fontWeight: '700', color: C.primaryDark },
  total: { borderTopColor: C.divider, borderTopWidth: 1, paddingVertical: 10 },
  totalLabel: { fontSize: 12, color: C.tSecondary },
  totalValue: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  bar: { flexDirection: 'row', gap: 12, backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingVertical: 12 },
  barButton: { flex: 1, minHeight: 50, borderRadius: 12 },
  backdrop: { flex: 1, backgroundColor: 'rgba(15,23,42,0.45)', justifyContent: 'flex-end' },
  backdropTap: { flex: 1 },
  sheet: { backgroundColor: C.surface, borderTopLeftRadius: 20, borderTopRightRadius: 20, paddingHorizontal: 20, paddingTop: 10, paddingBottom: 20 },
  handle: { alignSelf: 'center', width: 36, height: 4, borderRadius: 2, backgroundColor: C.border, marginBottom: 14 },
  sheetHead: { flexDirection: 'row', alignItems: 'flex-start', marginBottom: 6 },
  sheetTitle: { fontSize: 18, fontWeight: '800', color: C.tPrimary },
  close: { width: 34, height: 34, borderRadius: 17, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  option: { flexDirection: 'row', alignItems: 'center', gap: 12, minHeight: 60, borderRadius: 12, borderWidth: 1, borderColor: C.border, paddingHorizontal: 14, paddingVertical: 10, marginBottom: 8 },
  optionOn: { borderColor: C.primary, borderWidth: 2, backgroundColor: C.primaryBg },
  radio: { width: 22, height: 22, borderRadius: 11, borderWidth: 2, borderColor: C.border, alignItems: 'center', justifyContent: 'center' },
  radioOn: { backgroundColor: C.primary, borderColor: C.primary },
  sheetButtons: { flexDirection: 'row', gap: 12, marginTop: 8 },
});

const PILLS: Record<PillKind, { box: object; text: object }> = {
  lead: { box: { backgroundColor: C.primaryBg }, text: { color: C.primaryDark } },
  co: { box: { backgroundColor: C.muted }, text: { color: C.tSecondary } },
  assign: { box: { backgroundColor: C.surface, borderWidth: 1, borderColor: C.primaryEdge }, text: { color: C.primaryDark } },
  missing: { box: { backgroundColor: C.dangerBg }, text: { color: C.dangerText } },
};
