import React, { useCallback, useEffect, useState } from 'react';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isSuccess, useNavigation, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { textsOf, useT, type T } from '../content/texts';
import { caseSections, CLOSE_MEETING, formatBytes, loadCaseData, OPEN_MEETING, OWNER_VIDEO, SELFIE, SITE_TOUR, type ClearSection } from '../clearData';
import { PREFS } from '../db/stores';
import { baseRequest, ownerVideoSeconds, selfieSyncAllowed, siteTourSubmitted, submitEndAssessment, submitOwnerVideo, submitSiteTour, syncOpenMeeting, syncSelfie } from '../flows/submissions';
import {
  allowCloseMeetingSubmission,
  COMPLETED,
  EVIDENCE_SITE_TOUR,
  isLead,
  isOwnerVideoSubmitted,
  isSiteTourMilestone,
  numberedParameter as numbered,
  Status,
  SUBMITTED,
  type AllottedParameters,
  type ServiceResponse,
} from '../models';
import { milestoneLabel } from '../portfolio';
import { sectionsOf, tourCounts, tourMissingMessage } from '../siteTour';
import { C, HeroHeader, Page, SectionLabel, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { useSubmissionSuccess } from './FinalCommentsScreen';

type RowKind = 'openMeeting' | 'selfie' | 'siteTour' | 'ownerVideo' | 'closeMeeting';
/** `finalComments`: the saved closing meeting is a co-consultant's final comments. */
type PendingRow = { kind: RowKind; finalComments?: boolean };

/** The row's title as shown (Admin → Texts `sync.row.*`). */
const rowTitle = (t: T, row: PendingRow) => t(row.kind === 'closeMeeting' && row.finalComments ? 'sync.row.finalComments' : `sync.row.${row.kind}`);

const failure = (t: T, r: { errorMessage?: string | null } | null) => (r?.errorMessage?.trim() ? r.errorMessage : t('sync.failed'));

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
  const insets = useSafeAreaInsets();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const onSuccess = useSubmissionSuccess(t('sync.completed'));
  const d = app.details!;
  const [pending, setPending] = useState<PendingRow[] | null>(null);
  const [completed, setCompleted] = useState<AllottedParameters[]>(() => (d.allottedParameters ?? []).filter(p => p && p.status === COMPLETED));
  const [sections, setSections] = useState<ClearSection[]>([]);
  const [tourPhotos, setTourPhotos] = useState(0);
  const [lastSynced, setLastSynced] = useState<Date | null>(() => readLastSynced(app));

  /** showPendingDataSubmissionOptions + showCloseMeetingOption */
  const load = useCallback(async () => {
    const rows: PendingRow[] = [];
    if (await app.store.meeting(app.userId, true)) rows.push({ kind: 'openMeeting' });
    if (await app.store.selfie(app.userId)) rows.push({ kind: 'selfie' });
    const tour = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
    if (tour.length > 0 && !d.isSiteTourSubmitted) rows.push({ kind: 'siteTour' });
    setTourPhotos(tour.length);
    // 2026-12-01: milestone 3's Owner Video Byte once attached.
    if (d.ownerVideo?.status === Status.COMPLETED && !d.isOwnerVideoSubmitted) rows.push({ kind: 'ownerVideo' });
    // The Clear data sections of this case (their photo count and size), as the open case holds them.
    setSections(await loadCaseData(app, app.saId, app.zedId, app.details).then(c => caseSections(c, textsOf(app.texts)), () => []));
    setPending(rows);
  }, [app, d]);

  useEffect(() => {
    load();
  }, [load]);

  const [closeRow, setCloseRow] = useState<PendingRow | null>(null);
  useEffect(() => {
    // Once nothing else is pending and no completed parameter is left, the saved closing meeting is offered.
    if (pending == null || pending.length > 0 || completed.length > 0) return setCloseRow(null);
    app.store.meeting(app.userId, false).then(m => setCloseRow(m ? { kind: 'closeMeeting', finalComments: m.userType !== 1 } : null));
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
    if (alone) ui.toast(t('sync.submitted'));
    return true;
  };
  /** A send refused or failed: says why; Sync Now stops there. */
  const refuse = (message: string | null | undefined, long = true) => {
    ui.toast(message ?? t('sync.failed'), { long });
    return false;
  };

  /** Sends one queue item with its rules; false when it was not sent (Sync Now stops there). */
  const syncRow = async (row: PendingRow, alone = true): Promise<boolean> => {
    if (!(await isNetworkAvailable())) return refuse(t('sync.offline'), false);
    if (row.kind === 'openMeeting') {
      ui.showLoading(t('sync.pleaseWait'));
      const r = await syncOpenMeeting(app).catch(() => null);
      ui.hideLoading();
      if (!isSuccess(r)) return refuse(failure(t, r));
      removeRow('openMeeting');
      return done(alone);
    }
    if (row.kind === 'selfie') {
      if (!(await selfieSyncAllowed(app))) return refuse(t('sync.selfieNeedsMeeting'));
      ui.showLoading(t('sync.pleaseWait'));
      const r = await syncSelfie(app).catch(() => null);
      ui.hideLoading();
      if (!isSuccess(r)) return refuse(failure(t, r));
      removeRow('selfie');
      return done(alone);
    }
    if (row.kind === 'siteTour') {
      const allowed = !isLead(d) || ((await app.store.meeting(app.userId, true)) == null && d.isOpenMeetingSubmitted);
      if (!allowed) return refuse(t('sync.siteTourNeedsMeeting'));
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
        ui.showLoading(t('sync.pleaseWait'));
        const r = await submitSiteTour(app, photos).catch(() => null);
        ui.hideLoading();
        if (!isSuccess(r)) return refuse(failure(t, r));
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
        return refuse(t('sync.videoNeedsMeeting'));
      }
      const send = async () => {
        ui.showLoading(t('sync.uploadingVideo'));
        const r = await submitOwnerVideo(app).catch(() => null);
        ui.hideLoading();
        if (!isSuccess(r)) return refuse(failure(t, r));
        removeRow('ownerVideo');
        return done(alone);
      };
      return alone ? confirmWifi(send) : send();
    }
    // Closing meeting / final comments: only once every section is submitted.
    if (!allowCloseMeetingSubmission(d)) {
      ui.alert(null, t('sync.closeNeedsSections'), [{ text: t('common.ok'), onPress: () => nav.pop() }], false);
      return false;
    }
    const request = await app.store.meeting(app.userId, false);
    if (!request) return false;
    ui.showLoading(t('sync.closingWait'));
    let r: ServiceResponse | null = null;
    try {
      r = await submitEndAssessment(app, request, message => ui.toast(message, { long: true }));
    } catch {
      r = null;
    }
    ui.hideLoading();
    if (!isSuccess(r)) return refuse(failure(t, r));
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
        t('sync.wifiNote'),
        [
          {
            text: t('sync.wifiSync'),
            style: 'cancel',
            onPress: () => {
              send().then(resolve);
            },
          },
          { text: t('sync.wifiDismiss'), onPress: () => resolve(false) },
        ],
        false,
      ),
    );

  /** submitParameter: one completed parameter; false when it was not sent. */
  const submitParam = async (p: AllottedParameters, alone: boolean): Promise<boolean> => {
    if (!checkQuestionsData(p)) {
      ui.showAlert(t('sync.paramMissingData', { Parameter: p.parameterName }));
      return false;
    }
    if (!(await isNetworkAvailable())) return refuse(t('sync.paramOffline'));
    ui.showLoading(t('sync.pleaseWait'));
    let r: ServiceResponse | null = null;
    try {
      r = await app.api.submitParameter({ ...baseRequest(app), allottedParameterObj: p });
    } catch {
      r = null;
    }
    if (!isSuccess(r)) {
      ui.hideLoading();
      ui.toast(failure(t, r), { long: true });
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
    if (alone) ui.showAlert(t('sync.paramSubmitted'));
    return true;
  };

  const header = <HeroHeader title={t('sync.title')} subtitle={`${d.companyProfile?.msmeName ?? app.zedId} · ${milestoneLabel(d.milestone, t)}`} onBack={() => nav.pop()} />;
  if (pending == null) return <Page>{header}</Page>;

  const rows = closeRow ? [...pending, closeRow] : pending;
  // Already on the server: shown as Synced, nothing to do.
  const synced = ([
    isLead(d) && d.isOpenMeetingSubmitted && !pending.some(r => r.kind === 'openMeeting') ? { kind: 'openMeeting' } : null,
    d.isSelfieSubmitted && !pending.some(r => r.kind === 'selfie') ? { kind: 'selfie' } : null,
    d.isSiteTourSubmitted ? { kind: 'siteTour' } : null,
    isOwnerVideoSubmitted(d) ? { kind: 'ownerVideo' } : null,
  ] as Array<PendingRow | null>).filter((r): r is PendingRow => r != null);
  const queued = rows.length + completed.length;
  const nothing = queued === 0;
  const allSynced = nothing && synced.length > 0;

  const section = (kind: RowKind) => sections.find(s => s.id === SECTION_OF[kind]);
  const bytesOf = (kind: RowKind) => (section(kind)?.bytes ?? 0) + (kind === 'ownerVideo' ? d.ownerVideo?.size ?? 0 : 0);
  const detailOf = (kind: RowKind, sent: boolean): string => {
    // The design (14 Sync Data): "1 video · 58 sec · 42.3 MB".
    if (kind === 'ownerVideo' && d.ownerVideo?.videoPath) return t('sync.detail.video', { Seconds: ownerVideoSeconds(d.ownerVideo), Size: formatBytes(d.ownerVideo.size ?? 0) });
    const known = section(kind)?.detail;
    if (known) return known;
    if (sent) return t('sync.detail.onServer');
    return kind === 'siteTour' ? t(tourPhotos === 1 ? 'sync.detail.photos.one' : 'sync.detail.photos.other', { Count: tourPhotos }) : t('sync.detail.record');
  };
  const queuedBytes = rows.reduce((n, r) => n + bytesOf(r.kind), 0);
  const syncedBytes = synced.reduce((n, r) => n + bytesOf(r.kind), 0);
  const items = (n: number) => t(n === 1 ? 'sync.items.one' : 'sync.items.other', { Count: n });
  const lastLine = lastSynced ? t('sync.lastSynced', { When: syncedAt(lastSynced) }) : t('sync.neverSynced');

  /** Sync Now: every queued item in order, the Wi-Fi note once first when a large upload is in the queue. */
  const syncNow = async () => {
    if (!(await isNetworkAvailable())) return ui.toast(t('sync.offline'));
    const heavy = rows.some(r => r.kind === 'ownerVideo') || (rows.some(r => r.kind === 'siteTour') && tourPhotos > 5);
    const run = async (): Promise<boolean> => {
      for (const row of pending) if (!(await syncRow(row, false))) return false;
      for (const p of [...completed]) if (!(await submitParam(p, false))) return false;
      // The saved closing meeting goes last, once the rest is on the server (it ends the milestone on this phone).
      const close = await app.store.meeting(app.userId, false);
      if (close) return syncRow({ kind: 'closeMeeting', finalComments: close.userType !== 1 }, false);
      ui.toast(t('sync.allSyncedToast'));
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
              <Text style={[styles.bannerText, { color: C.warningText }]}>{t('sync.noData.banner')}</Text>
            </View>
            <View style={styles.empty}>
              <View style={styles.emptyWell}>
                <ZIcon name="sync" size={40} color={C.tMuted} />
              </View>
              <Text style={styles.emptyTitle} testID="no-data-title">
                {t('sync.noData.title')}
              </Text>
              <Text style={styles.emptyText}>{t('sync.noData.text')}</Text>
              {lastSynced ? (
                <View style={styles.lastRow}>
                  <View style={styles.lastWell}>
                    <ZIcon name="info" size={16} color={C.tMuted} />
                  </View>
                  <View>
                    <Text style={styles.lastTitle}>{t('sync.noData.lastSynced')}</Text>
                    <Text style={styles.lastText}>{syncedAt(lastSynced).replace(/^today/, 'Today')}</Text>
                  </View>
                </View>
              ) : null}
              <Pressable style={({ pressed }) => [styles.again, pressed && { opacity: 0.85 }]} onPress={() => load()} accessibilityRole="button" testID="check-again">
                <ZIcon name="sync" size={16} color={C.tPrimary} />
                <Text style={styles.againText}>{t('sync.noData.checkAgain')}</Text>
              </Pressable>
            </View>
          </View>
        ) : (
          <>
            <View style={[styles.banner, { backgroundColor: allSynced ? C.successBg : C.warningBg }]} testID={allSynced ? 'no-data' : 'sync-banner'}>
              <ZIcon name={allSynced ? 'check' : 'upload'} size={22} color={allSynced ? C.success : C.warning} />
              <View style={styles.bannerBody}>
                <Text style={styles.bannerTitle}>{allSynced ? t('sync.allSynced') : t('sync.waiting', { Amount: queuedBytes > 0 ? formatBytes(queuedBytes) : items(queued) })}</Text>
                <Text style={styles.bannerSub}>{lastLine}</Text>
              </View>
            </View>

            <SectionLabel label={allSynced ? t('sync.syncedItems') : t('sync.queue')} />
            {rows.map(row => (
              <SyncRow
                key={row.kind}
                icon={ICONS[row.kind]}
                title={rowTitle(t, row)}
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
                title={numbered(p)}
                subtitle={p.requirements ? t(p.requirements.length === 1 ? 'sync.param.questions.one' : 'sync.param.questions.other', { Count: p.requirements.length }) : t('sync.param.noQuestions')}
                status="queued"
                onPress={() => (pending.length > 0 ? ui.toast(t('sync.itemsAboveFirst'), { long: true }) : submitParam(p, true))}
                testID={`submit-param-${i}`}
              />
            ))}
            {synced.map(row => (
              <SyncRow key={`synced-${row.kind}`} icon={ICONS[row.kind]} title={rowTitle(t, row)} subtitle={detailOf(row.kind, true)} status="synced" testID={`synced-${row.kind}`} />
            ))}

            <View style={styles.total}>
              <View style={z.rowBetween}>
                <Text style={styles.totalLabel}>{allSynced ? t('sync.totalUploaded') : t('sync.totalToUpload')}</Text>
                <Text style={[styles.totalValue, allSynced && { color: C.success }]} testID="sync-total">
                  {allSynced ? (syncedBytes > 0 ? formatBytes(syncedBytes) : items(synced.length)) : queuedBytes > 0 ? formatBytes(queuedBytes) : items(queued)}
                </Text>
              </View>
              <Text style={styles.totalNote}>{t('sync.wifiRecommended')}</Text>
            </View>

            {allSynced ? null : (
              <>
                <View style={[styles.note, { backgroundColor: C.infoBg }]}>
                  <ZIcon name="wifi-off" size={18} color={C.info} />
                  <Text style={[styles.noteText, { color: C.infoText }]}>{t('sync.offlineNote')}</Text>
                </View>
                <View style={[styles.note, { backgroundColor: C.dangerBg }]} testID="phone-warning">
                  <ZIcon name="alert" size={18} color={C.danger} />
                  <Text style={[styles.noteText, { color: C.dangerText }]}>{t('sync.phoneWarning')}</Text>
                </View>
              </>
            )}
          </>
        )}
      </ZScroll>
      {/* 2026-12-03: clear of the phone's navigation bar (buttons were half hidden behind it). */}
      <View style={[styles.bar, { paddingBottom: 12 + insets.bottom }]}>
        <ZButton title={allSynced ? t('sync.upToDate') : t('sync.syncNow')} icon="sync" disabled={nothing} style={styles.barButton} testID="sync-now" onPress={syncNow} />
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
  const t = useT();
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
        <Text style={[styles.chipText, { color: queued ? C.warningText : C.successText }]}>{queued ? t('sync.queued') : t('sync.synced')}</Text>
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
