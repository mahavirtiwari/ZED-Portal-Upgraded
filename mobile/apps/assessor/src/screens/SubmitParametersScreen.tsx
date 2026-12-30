import React, { useCallback, useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { isFormChangedRefusal, isNetworkAvailable, isSuccess, useNavigation, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { PREFS } from '../db/stores';
import {
  basicInfoSubmitted,
  checkQuestionsData,
  needsBasicInfoFirst,
  selfieSyncAllowed,
  siteTourSubmitted,
  submitBasicInformation,
  submitEndAssessment,
  submitParameter,
  submitSiteTour,
  syncOpenMeeting,
  syncSelfie,
} from '../flows/submissions';
import { areAllParametersSubmitted, COMPLETED, EVIDENCE_SITE_TOUR, isSaBasicInfoCompleted, isSaBasicInfoSubmitted, SUBMITTED, type AllottedParameters, type AssessmentDetails, type ServiceResponse } from '../models';
import { sectionsOf, siteTourAsked, takesSiteTour, tourCounts, tourMissingMessage } from '../siteTour';
import { C, HeroHeader, Page, SectionLabel, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import { usePunchesBeforeClosing, useSubmissionSuccess } from './FinalCommentsScreen';
import { TickBox } from './ParametersScreens';

type PendingRow = { kind: 'openMeeting' | 'selfie' | 'siteTour' | 'basicInfo' | 'closeMeeting'; title: string };

/**
 * 2026-12-02 (the user: "captured Basic info … not able to sync … it is syncing with closing meeting"): the lead's Basic
 * Information saved on the phone (Save, or Submit offline) is a row of its own, as design 26 (Basic Info · SYNC); the closing
 * meeting still sends it first when it was not synced.
 */
const basicInfoPending = (d: AssessmentDetails) =>
  d.userType === 1 && !!d.saBasicInformation && isSaBasicInfoCompleted(d) && !isSaBasicInfoSubmitted(d);

const failure = (t: T, r: { errorMessage?: string | null } | null) => (r?.errorMessage?.trim() ? r.errorMessage : t('sync.failedToSubmit'));

/** SubmitParametersActivity ("Sync Assessment"): what is saved on the phone, then the completed parameters. */
export function SubmitParametersScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const onSuccess = useSubmissionSuccess();
  const punchesDone = usePunchesBeforeClosing();
  const t = useT();
  const d = app.details!;
  const [pending, setPending] = useState<PendingRow[] | null>(null);
  const [completed, setCompleted] = useState<AllottedParameters[]>(() => (d.allottedParameters ?? []).filter(p => p && p.status === COMPLETED));
  const [, rerender] = useState(0);

  /** showPendingDataSubmissionOptions + showCloseMeetingOption */
  const load = useCallback(async () => {
    const rows: PendingRow[] = [];
    if (await app.store.meeting(app.userId, true)) rows.push({ kind: 'openMeeting', title: t('sync.row.openingMeeting') });
    if (await app.store.selfie(app.userId)) rows.push({ kind: 'selfie', title: t('sync.row.selfie') });
    // 2026-12-03: the site tour is the lead's only; site tour photos a co-assessor's phone kept from before are not offered
    // (the server refuses them), so they never hold up the parameters. 2026-12-18: nor any when the unit's level has no site
    // tour (siteTourAsked).
    const tour = takesSiteTour(d) && siteTourAsked(d) ? await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR) : [];
    if (tour.length > 0 && !d.isSiteTourSubmitted) rows.push({ kind: 'siteTour', title: t('sync.row.siteTour') });
    if (basicInfoPending(d)) rows.push({ kind: 'basicInfo', title: t('sync.row.basicInfo') });
    setPending(rows);
  }, [app, d, t]);

  useEffect(() => {
    load();
  }, [load]);

  const [closeRow, setCloseRow] = useState<PendingRow | null>(null);
  useEffect(() => {
    // Once nothing else is pending and no completed parameter is left, the saved closing meeting is offered.
    if (pending == null || pending.length > 0 || completed.length > 0) return setCloseRow(null);
    if (areAllParametersSubmitted(d)) app.prefs.setBoolean(PREFS.siteTourStatus, 'Params', true);
    app.store.meeting(app.userId, false).then(m => setCloseRow(m ? { kind: 'closeMeeting', title: m.userType === 1 ? t('sync.row.closingMeeting') : t('sync.row.finalComments') } : null));
  }, [pending, completed, app, d, t]);

  const removeRow = (kind: PendingRow['kind']) => setPending(rows => (rows ?? []).filter(r => r.kind !== kind));

  const syncRow = async (row: PendingRow) => {
    if (!(await isNetworkAvailable())) return ui.toast(t('sync.noNetwork'));
    if (row.kind === 'openMeeting') {
      ui.showLoading(t('sync.pleaseWait'));
      const r = await syncOpenMeeting(app).catch(() => null);
      ui.hideLoading();
      if (isSuccess(r)) {
        removeRow('openMeeting');
        ui.toast(t('sync.submitted'));
      } else ui.toast(failure(t, r), { long: true });
    } else if (row.kind === 'selfie') {
      if (!(await selfieSyncAllowed(app))) return ui.toast(t('sync.selfieNeedsMeeting'), { long: true });
      ui.showLoading(t('sync.pleaseWait'));
      const r = await syncSelfie(app).catch(() => null);
      ui.hideLoading();
      if (isSuccess(r)) {
        removeRow('selfie');
        ui.toast(t('sync.submitted'));
      } else ui.toast(failure(t, r), { long: true });
    } else if (row.kind === 'siteTour') {
      const allowed = (await app.store.meeting(app.userId, true)) == null && d.isOpenMeetingSubmitted;
      if (!allowed) return ui.toast(t('sync.tourNeedsMeeting'), { long: true });
      const photos = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
      // 2026-11-28: the lead's site tour goes only once every section has its photos (the team's uploaded ones counted);
      // the server refuses it otherwise.
      const sections = sectionsOf(d);
      const missing = tourMissingMessage(app.texts, sections, tourCounts(sections, photos, false));
      if (missing) return ui.showAlert(missing);
      const send = async () => {
        ui.showLoading(t('sync.pleaseWait'));
        const r = await submitSiteTour(app, photos).catch(() => null);
        ui.hideLoading();
        if (isSuccess(r)) {
          await siteTourSubmitted(app);
          removeRow('siteTour');
          ui.toast(t('sync.submitted'));
        } else ui.toast(failure(t, r), { long: true });
      };
      if (photos.length > 5) {
        ui.alert(
          null,
          t('sync.slowNetwork.text'),
          [
            { text: t('sync.slowNetwork.sync'), style: 'cancel', onPress: send },
            { text: t('sync.slowNetwork.dismiss') },
          ],
          false,
        );
      } else send();
    } else if (row.kind === 'basicInfo') {
      if (!d.saBasicInformation) return;
      ui.showLoading(t('sync.pleaseWait'));
      const r = await submitBasicInformation(app, d.saBasicInformation).catch(() => null);
      ui.hideLoading();
      if (isSuccess(r)) {
        await basicInfoSubmitted(app);
        removeRow('basicInfo');
        ui.toast(t('sync.submitted'));
      } else {
        ui.toast(failure(t, r), { long: true });
        if (r?.errorMessage && isFormChangedRefusal(r.errorMessage)) await app.refreshBasicInfoForm();
      }
    } else {
      // Closing meeting / final comments: the lead's basic information first.
      const request = await app.store.meeting(app.userId, false);
      if (!request) return;
      // 2026-12-30 (rule 54): saved by an older app without its comments: they are entered now.
      if (!request.endComment?.trim()) return nav.push('FinalComments', { closeMeetingData: request, finalSubmission: request.userType === 2 });
      if (needsBasicInfoFirst(app) && d.saBasicInformation) {
        ui.showLoading();
        const b = await submitBasicInformation(app, d.saBasicInformation);
        ui.hideLoading();
        if (!isSuccess(b)) return ui.toast(b.errorMessage ?? t('sync.unknownError'));
        await basicInfoSubmitted(app);
      }
      // 2026-12-25: every punch first; a refused one is the assessor's choice.
      if (!(await punchesDone(t('sync.closingWait')))) return;
      let r: ServiceResponse | null = null;
      try {
        r = await submitEndAssessment(app, request);
      } catch {
        r = null;
      }
      ui.hideLoading();
      if (isSuccess(r)) {
        await app.store.clearMeeting(app.userId, false);
        setCloseRow(null);
        await onSuccess();
      } else ui.toast(failure(t, r), { long: true });
    }
  };

  /** submitParameter: one parameter; Sync All / Sync Selected go on with the next. */
  const submitOne = async (p: AllottedParameters, mode: 'one' | 'all' | 'selected'): Promise<void> => {
    if (!checkQuestionsData(p)) {
      ui.showAlert(t('sync.missingData', { Parameter: p.parameterName }));
      return;
    }
    if (!(await isNetworkAvailable())) return ui.toast(t('sync.noNetworkParameter'), { long: true });
    ui.showLoading(t('sync.pleaseWait'));
    let r: ServiceResponse | null = null;
    try {
      r = await submitParameter(app, p, () => ui.toast(t('sync.deleteLocalFailed')));
    } catch {
      r = null;
    }
    if (!isSuccess(r)) {
      ui.hideLoading();
      ui.toast(failure(t, r), { long: true });
      return;
    }
    const target = (d.allottedParameters ?? []).find(x => x?.parameterId?.toLowerCase() === p.parameterId?.toLowerCase());
    if (target) {
      target.status = SUBMITTED;
      target.isSelectedToSubmit = false;
    }
    await app.update();
    const rest = completed.filter(x => x !== p);
    setCompleted(rest);
    completed.splice(0, completed.length, ...rest);
    const nextSelected = rest.find(x => x.isSelectedToSubmit);
    const done = mode === 'one' || (mode === 'all' && rest.length === 0) || (mode === 'selected' && !nextSelected);
    if (done) {
      ui.hideLoading();
      ui.showAlert(t('sync.parameterSubmitted'));
    }
    if (mode === 'all' && rest.length > 0) return submitOne(rest[0]!, 'all');
    if (mode === 'selected' && nextSelected) return submitOne(nextSelected, 'selected');
  };

  const header = <HeroHeader title={t('sync.title')} subtitle={app.zedId} onBack={() => nav.pop()} />;
  if (pending == null) return <Page>{header}</Page>;

  const rows = closeRow ? [...pending, closeRow] : pending;
  const showParams = pending.length === 0;
  const canSyncParams = showParams && completed.length > 0;
  // Already on the server: shown as SYNCED, nothing to do.
  const synced = [
    d.userType === 1 && d.isOpenMeetingSubmitted && !pending.some(r => r.kind === 'openMeeting') ? t('sync.row.openingMeeting') : null,
    d.isSelfieSubmitted && !pending.some(r => r.kind === 'selfie') ? t('sync.row.selfie') : null,
    takesSiteTour(d) && d.isSiteTourSubmitted ? t('sync.row.siteTour') : null,
    d.userType === 1 && isSaBasicInfoSubmitted(d) ? t('sync.row.basicInfo') : null,
  ].filter((x): x is string => x != null);
  const submittedParams = (d.allottedParameters ?? []).filter(p => p && p.status === SUBMITTED);
  const nothing = rows.length === 0 && !canSyncParams;
  const allSynced = synced.length > 0 || submittedParams.length > 0;

  return (
    <Page testID="submit-parameters">
      {header}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <SectionLabel label={t('sync.sectionLabel')} />
        {nothing ? (
          <View testID="no-data">
            {allSynced ? (
              <Strip text={t('sync.allSynced')} tone="success" icon="check" />
            ) : (
              <Strip text={t('sync.nothingYet')} tone="warning" />
            )}
          </View>
        ) : (
          <Strip text={t('sync.ready')} tone="success" icon="check" />
        )}

        {rows.map(row => (
          <SyncRow key={row.kind} title={row.title} chip={<SyncChip onPress={() => syncRow(row)} testID={`sync-${row.kind}`} />} />
        ))}
        {synced.map(title => (
          <SyncRow key={title} title={title} chip={<SyncedChip />} />
        ))}

        {showParams && (completed.length > 0 || submittedParams.length > 0) ? (
          <>
            <SectionLabel label={t('sync.parametersLabel')} style={styles.paramsLabel} />
            {completed.map((p, i) => (
              <SyncRow
                key={`${p.parameterId}-${i}`}
                title={p.parameterName ?? ''}
                subtitle={p.requirements ? t('sync.paramCompleted', { Count: p.requirements.length }) : t('sync.paramNoRequirements')}
                tick={
                  <TickBox
                    checked={p.isSelectedToSubmit}
                    onChange={c => {
                      p.isSelectedToSubmit = c;
                      rerender(x => x + 1);
                    }}
                    testID={`select-${i}`}
                  />
                }
                chip={<SyncChip onPress={() => submitOne(p, 'one')} testID={`submit-param-${i}`} />}
              />
            ))}
            {submittedParams.map((p, i) => (
              <SyncRow key={`done-${p.parameterId}-${i}`} title={p.parameterName ?? ''} chip={<SyncedChip />} />
            ))}
          </>
        ) : null}
        {nothing && !allSynced ? <NoDataRows /> : null}

        <View style={styles.bulk}>
          <ZButton
            title={t('sync.syncSelected')}
            variant="secondary"
            disabled={!canSyncParams}
            style={[styles.bulkButton, canSyncParams && { backgroundColor: C.success, borderColor: C.success }]}
            testID="sync-selected"
            onPress={() => {
              const first = completed.find(x => x.isSelectedToSubmit);
              if (first) submitOne(first, 'selected');
              else ui.toast(t('sync.selectParameters'));
            }}
          />
          <ZButton title={t('sync.syncAll')} disabled={!canSyncParams} style={styles.bulkButton} testID="sync-all" onPress={() => submitOne(completed[0]!, 'all')} />
        </View>
      </ZScroll>
    </Page>
  );
}

/** A row of the sync list: tick box (parameters), title, status chip. */
function SyncRow({ title, subtitle, tick, chip, muted }: { title: string; subtitle?: string; tick?: React.ReactNode; chip: React.ReactNode; muted?: boolean }) {
  return (
    <View style={styles.row}>
      {tick ? <View style={styles.tick}>{tick}</View> : null}
      <View style={styles.rowText}>
        <Text style={[styles.rowTitle, muted && { color: C.tMuted }]}>{title}</Text>
        {subtitle ? <Text style={styles.rowSub}>{subtitle}</Text> : null}
      </View>
      {chip}
    </View>
  );
}

function SyncChip({ onPress, testID }: { onPress: () => void; testID: string }) {
  const t = useT();
  return (
    <Pressable style={({ pressed }) => [styles.chip, styles.chipSync, pressed && { opacity: 0.85 }]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <Text style={[styles.chipText, { color: C.tInverse }]}>{t('sync.chip.sync')}</Text>
    </Pressable>
  );
}

function SyncedChip() {
  const t = useT();
  return (
    <View style={[styles.chip, { backgroundColor: C.successBg }]}>
      <ZIcon name="check" size={14} color={C.success} />
      <Text style={[styles.chipText, styles.chipSynced]}>{t('sync.chip.synced')}</Text>
    </View>
  );
}

/** Nothing on the phone and nothing synced yet: the sections, each "NO DATA". */
function NoDataRows() {
  const t = useT();
  return (
    <>
      {[t('sync.row.openingMeeting'), t('sync.row.selfie'), t('sync.row.siteTour'), t('sync.row.parameters'), t('sync.row.closingMeeting')].map(title => (
        <SyncRow
          key={title}
          title={title}
          muted
          chip={
            <View style={[styles.chip, { backgroundColor: C.muted }]}>
              <Text style={[styles.chipText, { color: C.tMuted }]}>{t('sync.chip.noData')}</Text>
            </View>
          }
        />
      ))}
    </>
  );
}

const styles = StyleSheet.create({
  paramsLabel: { marginTop: 12 },
  row: { flexDirection: 'row', alignItems: 'center', minHeight: 56, backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, paddingHorizontal: 14, paddingVertical: 8, marginBottom: 8 },
  tick: { marginRight: 12 },
  rowText: { flex: 1, marginRight: 8 },
  rowTitle: { fontSize: 14, color: C.tPrimary },
  rowSub: { fontSize: 11, color: C.success, fontWeight: '600', marginTop: 2 },
  chip: { minWidth: 76, height: 32, borderRadius: 16, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', paddingHorizontal: 10 },
  chipSync: { backgroundColor: C.primary },
  chipText: { fontSize: 11, fontWeight: '700', letterSpacing: 0.3 },
  chipSynced: { color: C.success, marginLeft: 4 },
  bulk: { flexDirection: 'row', gap: 12, backgroundColor: C.surface, borderRadius: 14, borderWidth: 1, borderColor: C.border, padding: 16, marginTop: 8 },
  bulkButton: { flex: 1, borderRadius: 24 },
});
