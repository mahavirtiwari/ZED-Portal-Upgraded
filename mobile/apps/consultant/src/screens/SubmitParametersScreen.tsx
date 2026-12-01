import React, { useCallback, useEffect, useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isSuccess, useNavigation, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { caseSections, CLOSE_MEETING, formatBytes, loadCaseData, OPEN_MEETING, OWNER_VIDEO, SELFIE, SITE_TOUR, type ClearSection } from '../clearData';
import { PREFS } from '../db/stores';
import { baseRequest, ownerVideoSeconds, selfieSyncAllowed, siteTourSubmitted, submitEndAssessment, submitOwnerVideo, submitSiteTour, syncOpenMeeting, syncSelfie } from '../flows/submissions';
import {
  allowCloseMeetingSubmission,
  COMPLETED,
  EVIDENCE_SITE_TOUR,
  FAILED_TO_SUBMIT,
  isLead,
  isOwnerVideoSubmitted,
  isSiteTourMilestone,
  Status,
  SUBMITTED,
  type AllottedParameters,
  type ServiceResponse,
} from '../models';
import { milestoneLabel } from '../portfolio';
import { sectionsOf, tourCounts, tourMissingMessage } from '../siteTour';
import { C, HeroHeader, Page, SectionLabel, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { ASSESSMENT_COMPLETED, useSubmissionSuccess } from './FinalCommentsScreen';

type RowKind = 'openMeeting' | 'selfie' | 'siteTour' | 'ownerVideo' | 'closeMeeting';
type PendingRow = { kind: RowKind; title: string };

const failure = (r: { errorMessage?: string | null } | null) => (r?.errorMessage?.trim() ? r.errorMessage : FAILED_TO_SUBMIT);

const WIFI_NOTE = 'This might take a while, please make sure you have a strong network connection (Wi-Fi recommended)';
const OFFLINE_NOTE = 'Data capture works fully offline. Only this screen needs internet — submit the milestone after a complete sync.';
const PHONE_WARNING = 'Do not change the phone mid-milestone — unsynced data may be lost.';

/** checkQuestionsData: every requirement has a conformance. */
function checkQuestionsData(p: AllottedParameters | null | undefined): boolean {
  if (!p?.requirements?.length) return false;
  return p.requirements.every(q => (q.conformance ?? '').trim() !== '');
}

/** The Clear data sections behind each queue row (their photo count and size). */
const SECTION_OF: Record<RowKind, string> = { openMeeting: OPEN_MEETING, selfie: SELFIE, siteTour: SITE_TOUR, ownerVideo: OWNER_VIDEO, closeMeeting: CLOSE_MEETING };
const ICONS: Record<RowKind, IconName> = { openMeeting: 'users', selfie: 'camera', siteTour: 'image', ownerVideo: 'video', closeMeeting: 'users' };

// ------------------------------------------------------------------ last synced (this phone)

const lastSyncedKey = (app: SaApp) => `last_synced_${app.userId}`;
const readLastSynced = (app: SaApp): Date | null => {
  const v = app.prefs.get(PREFS.syncData, lastSyncedKey(app));
  const t = v ? Date.parse(v) : NaN;
  return Number.isNaN(t) ? null : new Date(t);
};
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** The design: "17 Feb 2026, 8:10 PM", "today, 6:42 PM". */
export function syncedAt(at: Date, now = new Date()): string {
  const h = at.getHours() % 12 || 12;
  const time = `${h}:${String(at.getMinutes()).padStart(2, '0')} ${at.getHours() < 12 ? 'AM' : 'PM'}`;
  const sameDay = at.getFullYear() === now.getFullYear() && at.getMonth() === now.getMonth() && at.getDate() === now.getDate();
  return sameDay ? `today, ${time}` : `${at.getDate()} ${MONTHS[at.getMonth()]} ${at.getFullYear()}, ${time}`;
}

/**
 * SubmitParametersActivity ("Sync Data"). 2026-12-01 (the approved designs, M2 "11 Sync Data" and M3 "14 Sync Data"): a
 * "waiting to upload" banner with the last sync, the SYNC QUEUE with each item's count, size and a Queued / Synced chip,
 * the total to upload, the offline note, the phone warning and one Sync Now; then "All data synced" or "Nothing to sync".
 * The queue keeps the old order and rules: the opening meeting, the selfie, the site tour, the Owner Video Byte, the
 * completed allotted parameters (this app's milestone screens work on their own copies, so there are none in practice),
 * then the saved closing meeting once nothing else is left. Sync Now sends them in that order and stops at the first one
 * refused; tapping a queued item sends it alone, as its SYNC button did.
 */
export function SubmitParametersScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const onSuccess = useSubmissionSuccess(ASSESSMENT_COMPLETED);
  const d = app.details!;
  const [pending, setPending] = useState<PendingRow[] | null>(null);
  const [completed, setCompleted] = useState<AllottedParameters[]>(() => (d.allottedParameters ?? []).filter(p => p && p.status === COMPLETED));
  const [sections, setSections] = useState<ClearSection[]>([]);
  const [tourPhotos, setTourPhotos] = useState(0);
  const [lastSynced, setLastSynced] = useState<Date | null>(() => readLastSynced(app));

  /** showPendingDataSubmissionOptions + showCloseMeetingOption */
  const load = useCallback(async () => {
    const rows: PendingRow[] = [];
    if (await app.store.meeting(app.userId, true)) rows.push({ kind: 'openMeeting', title: 'Opening Meeting' });
    if (await app.store.selfie(app.userId)) rows.push({ kind: 'selfie', title: 'Selfie on Site' });
    const tour = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
    if (tour.length > 0 && !d.isSiteTourSubmitted) rows.push({ kind: 'siteTour', title: 'Site Tour photographs' });
    setTourPhotos(tour.length);
    // 2026-12-01: milestone 3's Owner Video Byte once attached.
    if (d.ownerVideo?.status === Status.COMPLETED && !d.isOwnerVideoSubmitted) rows.push({ kind: 'ownerVideo', title: 'Owner Video Byte' });
    // The Clear data sections of this case (their photo count and size), as the open case holds them.
    setSections(await loadCaseData(app, app.saId, app.zedId, app.details).then(caseSections, () => []));
    setPending(rows);
  }, [app, d]);

  useEffect(() => {
    load();
  }, [load]);

  const [closeRow, setCloseRow] = useState<PendingRow | null>(null);
  useEffect(() => {
    // Once nothing else is pending and no completed parameter is left, the saved closing meeting is offered.
    if (pending == null || pending.length > 0 || completed.length > 0) return setCloseRow(null);
    app.store.meeting(app.userId, false).then(m => setCloseRow(m ? { kind: 'closeMeeting', title: m.userType === 1 ? 'Closing Meeting' : 'Final Comments' } : null));
  }, [pending, completed, app, d]);

  const markSynced = () => {
    const now = new Date();
    app.prefs.set(PREFS.syncData, lastSyncedKey(app), now.toISOString());
    setLastSynced(now);
  };
  const removeRow = (kind: RowKind) => {
    markSynced();
    setPending(rows => (rows ?? []).filter(r => r.kind !== kind));
  };
  /** Each send ends with a toast when sent alone; Sync Now says it once at the end. */
  const done = (alone: boolean) => {
    if (alone) ui.toast('Submitted successfully');
    return true;
  };
  /** A send refused or failed: says why; Sync Now stops there. */
  const refuse = (message: string | null | undefined, long = true) => {
    ui.toast(message ?? FAILED_TO_SUBMIT, { long });
    return false;
  };

  /** Sends one queue item with its rules; false when it was not sent (Sync Now stops there). */
  const syncRow = async (row: PendingRow, alone = true): Promise<boolean> => {
    if (!(await isNetworkAvailable())) return refuse('Network is not available', false);
    if (row.kind === 'openMeeting') {
      ui.showLoading('Please Wait...');
      const r = await syncOpenMeeting(app).catch(() => null);
      ui.hideLoading();
      if (!isSuccess(r)) return refuse(failure(r));
      removeRow('openMeeting');
      return done(alone);
    }
    if (row.kind === 'selfie') {
      if (!(await selfieSyncAllowed(app))) return refuse('Please sync Opening Meeting data to sync Selfie');
      ui.showLoading('Please Wait...');
      const r = await syncSelfie(app).catch(() => null);
      ui.hideLoading();
      if (!isSuccess(r)) return refuse(failure(r));
      removeRow('selfie');
      return done(alone);
    }
    if (row.kind === 'siteTour') {
      const allowed = !isLead(d) || ((await app.store.meeting(app.userId, true)) == null && d.isOpenMeetingSubmitted);
      if (!allowed) return refuse('Please sync Opening Meeting data to sync Site Tour photos');
      const photos = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
      // 2026-11-28: the lead's site tour (milestones 1 and 3 since 2026-12-01) goes only once every section has its photos
      // (the team's uploaded ones of the milestone counted); the server refuses it otherwise. The co-consultant's photos join
      // the team's tour.
      if (isLead(d) && isSiteTourMilestone(d)) {
        const tourSections = sectionsOf(d);
        const missing = tourMissingMessage(app.texts, tourSections, tourCounts(tourSections, photos, false));
        if (missing) {
          ui.showAlert(missing);
          return false;
        }
      }
      const send = async () => {
        ui.showLoading('Please Wait...');
        const r = await submitSiteTour(app, photos).catch(() => null);
        ui.hideLoading();
        if (!isSuccess(r)) return refuse(failure(r));
        await siteTourSubmitted(app, photos);
        removeRow('siteTour');
        return done(alone);
      };
      // Sync Now asked about the network once before it started.
      if (alone && photos.length > 5) return confirmWifi(send);
      return send();
    }
    if (row.kind === 'ownerVideo') {
      // The server takes it once the opening meeting is there (as the site tour).
      if ((await app.store.meeting(app.userId, true)) != null || !d.isOpenMeetingSubmitted) {
        return refuse('Please sync Opening Meeting data to sync the Owner Video Byte');
      }
      const send = async () => {
        ui.showLoading('Uploading the video. This might take a while, Please Wait...');
        const r = await submitOwnerVideo(app).catch(() => null);
        ui.hideLoading();
        if (!isSuccess(r)) return refuse(failure(r));
        removeRow('ownerVideo');
        return done(alone);
      };
      return alone ? confirmWifi(send) : send();
    }
    // Closing meeting / final comments: only once every section is submitted.
    if (!allowCloseMeetingSubmission(d)) {
      ui.alert(null, 'Please submit all the sections in order to close the meeting', [{ text: 'OK', onPress: () => nav.pop() }], false);
      return false;
    }
    const request = await app.store.meeting(app.userId, false);
    if (!request) return false;
    ui.showLoading('This might take a while, Please Wait...');
    let r: ServiceResponse | null = null;
    try {
      r = await submitEndAssessment(app, request, message => ui.toast(message, { long: true }));
    } catch {
      r = null;
    }
    ui.hideLoading();
    if (!isSuccess(r)) return refuse(failure(r));
    markSynced();
    await app.store.clearMeeting(app.userId, false);
    setCloseRow(null);
    await onSuccess();
    return true;
  };

  /** The Wi-Fi note before a large upload; resolves with the send's result (false when dismissed). */
  const confirmWifi = (send: () => Promise<boolean>) =>
    new Promise<boolean>(resolve =>
      ui.alert(
        null,
        WIFI_NOTE,
        [
          {
            text: 'Sync',
            style: 'cancel',
            onPress: () => {
              send().then(resolve);
            },
          },
          { text: 'Dismiss', onPress: () => resolve(false) },
        ],
        false,
      ),
    );

  /** submitParameter: one completed parameter; false when it was not sent. */
  const submitParam = async (p: AllottedParameters, alone: boolean): Promise<boolean> => {
    if (!checkQuestionsData(p)) {
      ui.showAlert(`There is seems to be missing data in the ${p.parameterName} parameter. Please recheck and submit.`);
      return false;
    }
    if (!(await isNetworkAvailable())) return refuse('Network not available');
    ui.showLoading('Please Wait...');
    let r: ServiceResponse | null = null;
    try {
      r = await app.api.submitParameter({ ...baseRequest(app), allottedParameterObj: p });
    } catch {
      r = null;
    }
    if (!isSuccess(r)) {
      ui.hideLoading();
      ui.toast(failure(r), { long: true });
      return false;
    }
    const target = (d.allottedParameters ?? []).find(x => x?.parameterId?.toLowerCase() === p.parameterId?.toLowerCase());
    if (target) {
      target.status = SUBMITTED;
      target.isSelectedToSubmit = false;
    }
    await app.update();
    const rest = completed.filter(x => x !== p);
    completed.splice(0, completed.length, ...rest);
    setCompleted(rest);
    markSynced();
    ui.hideLoading();
    if (alone) ui.showAlert('Parameter submitted successfully');
    return true;
  };

  const header = <HeroHeader title="Sync Data" subtitle={`${d.companyProfile?.msmeName ?? app.zedId} · ${milestoneLabel(d.milestone)}`} onBack={() => nav.pop()} />;
  if (pending == null) return <Page>{header}</Page>;

  const rows = closeRow ? [...pending, closeRow] : pending;
  // Already on the server: shown as Synced, nothing to do.
  const synced = ([
    isLead(d) && d.isOpenMeetingSubmitted && !pending.some(r => r.kind === 'openMeeting') ? { kind: 'openMeeting', title: 'Opening Meeting' } : null,
    d.isSelfieSubmitted && !pending.some(r => r.kind === 'selfie') ? { kind: 'selfie', title: 'Selfie on Site' } : null,
    d.isSiteTourSubmitted ? { kind: 'siteTour', title: 'Site Tour photographs' } : null,
    isOwnerVideoSubmitted(d) ? { kind: 'ownerVideo', title: 'Owner Video Byte' } : null,
  ] as Array<PendingRow | null>).filter((t): t is PendingRow => t != null);
  const queued = rows.length + completed.length;
  const nothing = queued === 0;
  const allSynced = nothing && synced.length > 0;

  const section = (kind: RowKind) => sections.find(s => s.id === SECTION_OF[kind]);
  const bytesOf = (kind: RowKind) => (section(kind)?.bytes ?? 0) + (kind === 'ownerVideo' ? d.ownerVideo?.size ?? 0 : 0);
  const detailOf = (kind: RowKind, sent: boolean): string => {
    // The design (14 Sync Data): "1 video · 58 sec · 42.3 MB".
    if (kind === 'ownerVideo' && d.ownerVideo?.videoPath) return `1 video · ${ownerVideoSeconds(d.ownerVideo)} sec · ${formatBytes(d.ownerVideo.size ?? 0)}`;
    const known = section(kind)?.detail;
    if (known) return known;
    if (sent) return 'On the server';
    return kind === 'siteTour' ? `${tourPhotos} photo${tourPhotos === 1 ? '' : 's'}` : '1 record';
  };
  const queuedBytes = rows.reduce((n, r) => n + bytesOf(r.kind), 0);
  const syncedBytes = synced.reduce((n, r) => n + bytesOf(r.kind), 0);
  const items = (n: number) => `${n} item${n === 1 ? '' : 's'}`;
  const lastLine = lastSynced ? `Last synced ${syncedAt(lastSynced)}` : 'Not synced from this phone yet';

  /** Sync Now: every queued item in order, the Wi-Fi note once first when a large upload is in the queue. */
  const syncNow = async () => {
    if (!(await isNetworkAvailable())) return ui.toast('Network is not available');
    const heavy = rows.some(r => r.kind === 'ownerVideo') || (rows.some(r => r.kind === 'siteTour') && tourPhotos > 5);
    const run = async (): Promise<boolean> => {
      for (const row of pending) if (!(await syncRow(row, false))) return false;
      for (const p of [...completed]) if (!(await submitParam(p, false))) return false;
      // The saved closing meeting goes last, once the rest is on the server (it ends the milestone on this phone).
      const close = await app.store.meeting(app.userId, false);
      if (close) return syncRow({ kind: 'closeMeeting', title: close.userType === 1 ? 'Closing Meeting' : 'Final Comments' }, false);
      ui.toast('All data synced');
      return true;
    };
    if (heavy) await confirmWifi(run);
    else await run();
  };

  return (
    <Page testID="submit-parameters">
      {header}
      <ZScroll contentContainerStyle={z.screenPad}>
        {nothing && !allSynced ? (
          <View testID="no-data">
            <View style={[styles.banner, styles.bannerSlim, { backgroundColor: C.warningBg }]}>
              <ZIcon name="alert" size={20} color={C.warning} />
              <Text style={[styles.bannerText, { color: C.warningText }]}>No data available to sync at this time.</Text>
            </View>
            <View style={styles.empty}>
              <View style={styles.emptyWell}>
                <ZIcon name="sync" size={40} color={C.tMuted} />
              </View>
              <Text style={styles.emptyTitle} testID="no-data-title">
                Nothing to sync
              </Text>
              <Text style={styles.emptyText}>All captured data is already up to date. There are no pending items to send to the server right now.</Text>
              {lastSynced ? (
                <View style={styles.lastRow}>
                  <View style={styles.lastWell}>
                    <ZIcon name="info" size={16} color={C.tMuted} />
                  </View>
                  <View>
                    <Text style={styles.lastTitle}>Last synced successfully</Text>
                    <Text style={styles.lastText}>{syncedAt(lastSynced).replace(/^today/, 'Today')}</Text>
                  </View>
                </View>
              ) : null}
              <Pressable style={({ pressed }) => [styles.again, pressed && { opacity: 0.85 }]} onPress={() => load()} accessibilityRole="button" testID="check-again">
                <ZIcon name="sync" size={16} color={C.tPrimary} />
                <Text style={styles.againText}>Check again</Text>
              </Pressable>
            </View>
          </View>
        ) : (
          <>
            <View style={[styles.banner, { backgroundColor: allSynced ? C.successBg : C.warningBg }]} testID={allSynced ? 'no-data' : 'sync-banner'}>
              <ZIcon name={allSynced ? 'check' : 'upload'} size={22} color={allSynced ? C.success : C.warning} />
              <View style={styles.bannerBody}>
                <Text style={styles.bannerTitle}>{allSynced ? 'All data synced' : `${queuedBytes > 0 ? formatBytes(queuedBytes) : items(queued)} waiting to upload`}</Text>
                <Text style={styles.bannerSub}>{lastLine}</Text>
              </View>
            </View>

            <SectionLabel label={allSynced ? 'Synced items' : 'Sync queue'} />
            {rows.map(row => (
              <SyncRow
                key={row.kind}
                icon={ICONS[row.kind]}
                title={row.title}
                subtitle={detailOf(row.kind, false)}
                status="queued"
                onPress={() => syncRow(row)}
                testID={`sync-${row.kind}`}
              />
            ))}
            {completed.map((p, i) => (
              <SyncRow
                key={`${p.parameterId}-${i}`}
                icon="clipboard"
                title={p.parameterName ?? ''}
                subtitle={p.requirements ? `${p.requirements.length} question${p.requirements.length === 1 ? '' : 's'} · Completed` : '0 questions'}
                status="queued"
                onPress={() => (pending.length > 0 ? ui.toast('Please sync the items above first', { long: true }) : submitParam(p, true))}
                testID={`submit-param-${i}`}
              />
            ))}
            {synced.map(row => (
              <SyncRow key={`synced-${row.kind}`} icon={ICONS[row.kind]} title={row.title} subtitle={detailOf(row.kind, true)} status="synced" testID={`synced-${row.kind}`} />
            ))}

            <View style={styles.total}>
              <View style={z.rowBetween}>
                <Text style={styles.totalLabel}>{allSynced ? 'Total uploaded' : 'Total to upload'}</Text>
                <Text style={[styles.totalValue, allSynced && { color: C.success }]} testID="sync-total">
                  {allSynced ? (syncedBytes > 0 ? formatBytes(syncedBytes) : items(synced.length)) : queuedBytes > 0 ? formatBytes(queuedBytes) : items(queued)}
                </Text>
              </View>
              <Text style={styles.totalNote}>Wi-Fi recommended for photo and video uploads</Text>
            </View>

            {allSynced ? null : (
              <>
                <View style={[styles.note, { backgroundColor: C.infoBg }]}>
                  <ZIcon name="wifi-off" size={18} color={C.info} />
                  <Text style={[styles.noteText, { color: C.infoText }]}>{OFFLINE_NOTE}</Text>
                </View>
                <View style={[styles.note, { backgroundColor: C.dangerBg }]} testID="phone-warning">
                  <ZIcon name="alert" size={18} color={C.danger} />
                  <Text style={[styles.noteText, { color: C.dangerText }]}>{PHONE_WARNING}</Text>
                </View>
              </>
            )}
          </>
        )}
      </ZScroll>
      <View style={styles.bar}>
        <ZButton title={allSynced ? 'Everything is up to date' : 'Sync Now'} icon="sync" disabled={nothing} style={styles.barButton} testID="sync-now" onPress={syncNow} />
      </View>
    </Page>
  );
}

/** A row of the sync queue: icon well, title, count and size, Queued / Synced chip. */
function SyncRow({
  icon,
  title,
  subtitle,
  status,
  onPress,
  testID,
}: {
  icon: IconName;
  title: string;
  subtitle: string;
  status: 'queued' | 'synced';
  onPress?: () => void;
  testID: string;
}) {
  const queued = status === 'queued';
  return (
    <Pressable
      style={({ pressed }) => [styles.row, pressed && onPress && { opacity: 0.85 }]}
      onPress={onPress}
      disabled={!onPress}
      accessibilityRole={onPress ? 'button' : undefined}
      testID={testID}>
      <View style={styles.well}>
        <ZIcon name={icon} size={20} color={C.primaryDark} />
      </View>
      <View style={styles.rowText}>
        <Text style={styles.rowTitle}>{title}</Text>
        <Text style={styles.rowSub}>{subtitle}</Text>
      </View>
      <View style={[styles.chip, { backgroundColor: queued ? C.warningBg : C.successBg }]}>
        <Text style={[styles.chipText, { color: queued ? C.warningText : C.successText }]}>{queued ? 'Queued' : 'Synced'}</Text>
      </View>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  banner: { flexDirection: 'row', alignItems: 'center', borderRadius: 14, paddingHorizontal: 16, paddingVertical: 18, marginBottom: 4 },
  bannerSlim: { paddingVertical: 12, marginBottom: 12 },
  bannerBody: { flex: 1, marginLeft: 14 },
  bannerTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  bannerSub: { fontSize: 12, color: C.tSecondary, marginTop: 2 },
  bannerText: { flex: 1, fontSize: 12, fontWeight: '500', marginLeft: 10 },
  row: { flexDirection: 'row', alignItems: 'center', minHeight: 64, backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, paddingHorizontal: 14, paddingVertical: 12, marginBottom: 8 },
  well: { width: 36, height: 36, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 14 },
  rowText: { flex: 1, marginRight: 8 },
  rowTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  rowSub: { fontSize: 12, color: C.tMuted, marginTop: 2 },
  chip: { minHeight: 22, borderRadius: 11, paddingHorizontal: 10, paddingVertical: 2, alignItems: 'center', justifyContent: 'center' },
  chipText: { fontSize: 12, fontWeight: '700' },
  total: { backgroundColor: C.surface, borderRadius: 12, borderWidth: 1, borderColor: C.border, padding: 14, marginBottom: 12 },
  totalLabel: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  totalValue: { fontSize: 14, fontWeight: '700', color: C.primaryDark },
  totalNote: { fontSize: 11, color: C.tMuted, marginTop: 6 },
  note: { flexDirection: 'row', alignItems: 'flex-start', borderRadius: 12, padding: 14, marginBottom: 10 },
  noteText: { flex: 1, fontSize: 12, fontWeight: '500', marginLeft: 12, lineHeight: 17 },
  empty: { alignItems: 'center', backgroundColor: C.surface, borderRadius: 14, borderWidth: 1, borderColor: C.border, paddingVertical: 28, paddingHorizontal: 24 },
  emptyWell: { width: 110, height: 110, borderRadius: 55, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  emptyTitle: { fontSize: 18, fontWeight: '700', color: C.tPrimary, marginTop: 18 },
  emptyText: { fontSize: 13, color: C.tSecondary, marginTop: 8, textAlign: 'center', lineHeight: 19 },
  lastRow: { flexDirection: 'row', alignItems: 'center', alignSelf: 'stretch', borderTopColor: C.divider, borderTopWidth: 1, marginTop: 18, paddingTop: 16 },
  lastWell: { width: 32, height: 32, borderRadius: 16, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
  lastTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  lastText: { fontSize: 12, color: C.tMuted, marginTop: 2 },
  again: { flexDirection: 'row', alignItems: 'center', minHeight: 40, borderRadius: 20, backgroundColor: C.muted, paddingHorizontal: 18, marginTop: 14 },
  againText: { fontSize: 13, fontWeight: '700', color: C.tPrimary, marginLeft: 8 },
  bar: { backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingVertical: 12 },
  barButton: { minHeight: 52, borderRadius: 12 },
});
