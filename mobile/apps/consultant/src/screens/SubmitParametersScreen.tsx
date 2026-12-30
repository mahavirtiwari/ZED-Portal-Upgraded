import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { AppTexts, isNetworkAvailable, isStalled, isSuccess, useNavigation, useUi, type SyncJob } from '@zed/shared';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { BUILT_IN_TEXTS } from '../content/builtInTexts';
import { textsOf, useT, type T } from '../content/texts';
import { caseSections, CLOSE_MEETING, formatBytes, loadCaseData, OPEN_MEETING, OWNER_VIDEO, SELFIE, SITE_TOUR, type ClearSection } from '../clearData';
import { PREFS } from '../db/stores';
import { ownerVideoSeconds, selfieSyncAllowed, siteTourSubmitted, submitEndAssessment, submitOwnerVideo, submitSiteTour, syncOpenMeeting, syncSelfie } from '../flows/submissions';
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
import { syncNow as sendQueued } from '../sync/queue';
import { milestoneLabel } from '../portfolio';
import { sectionsOf, siteTourAsked, tourCounts, tourMissingMessage } from '../siteTour';
import { C, HeroHeader, Page, SectionLabel, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { usePunchesBeforeClosing, useSubmissionSuccess } from './FinalCommentsScreen';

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
/** The standard wording, for callers without the app's texts. */
const standardT = textsOf(new AppTexts(null, BUILT_IN_TEXTS));

/**
 * The design: "17 Feb 2026, 8:10 PM", "today, 6:42 PM" ("Today, ..." with `capital`). 2026-12-04 (audit L2): the words,
 * month names and AM / PM are Admin texts (`sync.when.*`).
 */
export function syncedAt(at: Date, now = new Date(), t: T = standardT, capital = false): string {
  const h = at.getHours() % 12 || 12;
  const months = t('sync.when.months').split(',').map(m => m.trim());
  const time = t('sync.when.time', { Hour: h, Minute: String(at.getMinutes()).padStart(2, '0'), AmPm: at.getHours() < 12 ? t('sync.when.am') : t('sync.when.pm') });
  const sameDay = at.getFullYear() === now.getFullYear() && at.getMonth() === now.getMonth() && at.getDate() === now.getDate();
  if (sameDay) return t(capital ? 'sync.when.todayTitle' : 'sync.when.today', { Time: time });
  return t('sync.when.date', { Day: at.getDate(), Month: months[at.getMonth()] ?? String(at.getMonth() + 1), Year: at.getFullYear(), Time: time });
}

/** A queued attendance or training send's title (Admin → Texts `sync.row.*`). */
const jobTitle = (t: T, job: SyncJob) =>
  job.kind === 'attendance'
    ? t(job.payload.type === 'LOGIN' ? 'sync.row.punchIn' : 'sync.row.punchOut')
    : job.kind === 'training'
      ? t(job.payload.handholding === true ? 'sync.row.handholdingTraining' : 'sync.row.zedTraining')
      : job.label;

/**
 * SubmitParametersActivity ("Sync Data"). 2026-12-01 (the approved designs, M2 "11 Sync Data" and M3 "14 Sync Data"): a
 * "waiting to upload" banner with the last sync, the SYNC QUEUE with each item's count, size and a Queued / Synced chip,
 * the total to upload, the offline note, the phone warning and one Sync Now; then "All data synced" or "Nothing to sync".
 * The queue keeps the old order and rules: the opening meeting, the selfie, the site tour, the Owner Video Byte, the
 * completed allotted parameters (this app's milestone screens work on their own copies, so there are none in practice),
 * then the saved closing meeting once nothing else is left. Sync Now sends them in that order; tapping a queued item sends
 * it alone, as its SYNC button did.
 * 2026-12-04 (audit M7): Sync Now goes on past an item that is refused (the items that need it are refused by their own
 * checks) and says at the end what was not sent and why; the closing meeting goes only when everything else went. The
 * queued attendance punches and trainings of the case are listed too (failed ones with their reason) and sent first, the
 * failed ones tried again. A completed parameter is no longer sent to SA/SubmitParameter, which saves nothing on the
 * server (its milestone screen sent it already); it is marked submitted on the phone.
 */
export function SubmitParametersScreen() {
  const app = useSa();
  const insets = useSafeAreaInsets();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const onSuccess = useSubmissionSuccess(t('sync.completed'));
  const punchesDone = usePunchesBeforeClosing();
  const d = app.details!;
  const [pending, setPending] = useState<PendingRow[] | null>(null);
  const [completed, setCompleted] = useState<AllottedParameters[]>(() => (d.allottedParameters ?? []).filter(p => p && p.status === COMPLETED));
  const [sections, setSections] = useState<ClearSection[]>([]);
  const [tourPhotos, setTourPhotos] = useState(0);
  const [lastSynced, setLastSynced] = useState<Date | null>(() => readLastSynced(app));
  const [jobs, setJobs] = useState<SyncJob[]>([]);
  // 2026-12-04 (audit H5): one send at a time; a second tap while one runs does nothing.
  const busy = useRef(false);
  const once = async (work: () => Promise<unknown>) => {
    if (busy.current) return;
    busy.current = true;
    try {
      await work();
    } finally {
      busy.current = false;
    }
  };

  /** showPendingDataSubmissionOptions + showCloseMeetingOption */
  const load = useCallback(async () => {
    const rows: PendingRow[] = [];
    if (await app.store.meeting(app.userId, true)) rows.push({ kind: 'openMeeting' });
    if (await app.store.selfie(app.userId)) rows.push({ kind: 'selfie' });
    const tour = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
    // 2026-12-18: not offered at a site tour milestone whose unit has no site tour (siteTourAsked; the server refuses it).
    if (tour.length > 0 && !d.isSiteTourSubmitted && (!isSiteTourMilestone(d) || siteTourAsked(d))) rows.push({ kind: 'siteTour' });
    setTourPhotos(tour.length);
    // 2026-12-01: milestone 3's Owner Video Byte once attached.
    if (d.ownerVideo?.status === Status.COMPLETED && !d.isOwnerVideoSubmitted) rows.push({ kind: 'ownerVideo' });
    // The Clear data sections of this case (their photo count and size), as the open case holds them.
    setSections(await loadCaseData(app, app.saId, app.zedId, app.details).then(c => caseSections(c, textsOf(app.texts)), () => []));
    setPending(rows);
  }, [app, d]);

  // The case's queued punches and trainings (the opening meeting is its own row above), as the queue changes.
  const loadJobs = useCallback(async () => {
    const list = await app.queue.list(app.userId).catch(() => [] as SyncJob[]);
    setJobs(list.filter(j => j.kind === 'attendance' || j.kind === 'training'));
  }, [app]);

  useEffect(() => {
    load().catch(() => setPending([]));
    loadJobs();
    return app.queue.subscribe(() => {
      loadJobs();
    });
  }, [load, loadJobs, app]);

  const [closeRow, setCloseRow] = useState<PendingRow | null>(null);
  useEffect(() => {
    // Once nothing else is pending and no completed parameter is left, the saved closing meeting is offered.
    if (pending == null || pending.length > 0 || completed.length > 0) return setCloseRow(null);
    app.store
      .meeting(app.userId, false)
      .then(m => setCloseRow(m ? { kind: 'closeMeeting', finalComments: m.userType !== 1 } : null))
      .catch(() => setCloseRow(null));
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
  /** Sends one queue item with its rules; false when it was not sent. Sync Now passes `report` to collect why. */
  const syncRow = async (row: PendingRow, alone = true, report?: (message: string) => void): Promise<boolean> => {
    /** A send refused or failed: says why (Sync Now says it once at the end). */
    const refuse = (message: string | null | undefined, long = true) => {
      if (report) report(message ?? t('sync.failed'));
      else ui.toast(message ?? t('sync.failed'), { long });
      return false;
    };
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
          if (report) return refuse(missing);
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
      if (report) return refuse(t('sync.closeNeedsSections'));
      ui.alert(null, t('sync.closeNeedsSections'), [{ text: t('common.ok'), onPress: () => nav.pop() }], false);
      return false;
    }
    const request = await app.store.meeting(app.userId, false);
    if (!request) return false;
    // 2026-12-30 (rule 54): saved by an older app without its comments: they are entered now.
    if (!request.endComment?.trim()) {
      if (report) return refuse(t(request.userType === 2 ? 'finalComments.commentMissingFinal' : 'finalComments.commentMissing'));
      nav.push('FinalComments', { closeMeetingData: request, finalSubmission: request.userType === 2 });
      return false;
    }
    // 2026-12-26: every punch first; a refused one is the consultant's choice.
    if (!(await punchesDone(t('sync.closingWait')))) return false;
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

  /**
   * submitParameter: one completed parameter; false when it was not done. 2026-12-04 (audit M7): SA/SubmitParameter saves
   * nothing on the consultancy server (ConsultancySAController.SubmitParameter), so it is no longer called; the parameter
   * is marked submitted on the phone as its answer did.
   */
  const submitParam = async (p: AllottedParameters, alone: boolean, report?: (message: string) => void): Promise<boolean> => {
    if (!checkQuestionsData(p)) {
      const message = t('sync.paramMissingData', { Parameter: p.parameterName });
      if (report) report(message);
      else ui.showAlert(message);
      return false;
    }
    ui.showLoading(t('sync.pleaseWait'));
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
  const failedJobs = jobs.filter(j => j.status === 'failed').length;
  // Already on the server: shown as Synced, nothing to do.
  const synced = ([
    isLead(d) && d.isOpenMeetingSubmitted && !pending.some(r => r.kind === 'openMeeting') ? { kind: 'openMeeting' } : null,
    d.isSelfieSubmitted && !pending.some(r => r.kind === 'selfie') ? { kind: 'selfie' } : null,
    d.isSiteTourSubmitted ? { kind: 'siteTour' } : null,
    isOwnerVideoSubmitted(d) ? { kind: 'ownerVideo' } : null,
  ] as Array<PendingRow | null>).filter((r): r is PendingRow => r != null);
  const queued = rows.length + completed.length + jobs.length;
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
  const lastLine = lastSynced ? t('sync.lastSynced', { When: syncedAt(lastSynced, new Date(), t) }) : t('sync.neverSynced');

  /**
   * Sync Now: the queued punches and trainings (failed ones tried again), then every item in order, going on past one
   * refused; the Wi-Fi note once first when a large upload is in the queue. What was not sent is said once at the end.
   */
  const syncNow = () =>
    once(async () => {
      if (!(await isNetworkAvailable())) return ui.toast(t('sync.offline'));
      const heavy = rows.some(r => r.kind === 'ownerVideo') || (rows.some(r => r.kind === 'siteTour') && tourPhotos > 5);
      const run = async (): Promise<boolean> => {
        const failures: string[] = [];
        const report = (title: string) => (message: string) => failures.push(t('sync.failedItem', { Item: title, Message: message }));
        if (jobs.length > 0) {
          ui.showLoading(t('sync.pleaseWait'));
          const summary = await sendQueued(app, { retryFailed: true, force: true }).catch(() => null);
          ui.hideLoading();
          for (const j of summary?.failed ?? []) failures.push(t('sync.failedItem', { Item: jobTitle(t, j), Message: j.lastError || t('sync.failed') }));
          for (const j of summary?.retrying ?? []) failures.push(t('sync.failedItem', { Item: jobTitle(t, j), Message: t('sync.retryLater') }));
          if (summary?.offline) failures.push(t('sync.offline'));
          await loadJobs();
        }
        for (const row of pending) await syncRow(row, false, report(rowTitle(t, row)));
        for (const p of [...completed]) await submitParam(p, false, report(numbered(p)));
        // The saved closing meeting goes last, once the rest is on the server (it ends the milestone on this phone).
        const close = failures.length === 0 ? await app.store.meeting(app.userId, false) : null;
        if (close) {
          const row: PendingRow = { kind: 'closeMeeting', finalComments: close.userType !== 1 };
          if (await syncRow(row, false, report(rowTitle(t, row)))) return true;
        }
        if (failures.length > 0) {
          ui.alert(t('sync.someFailed.title'), failures.join('\n\n'), [{ text: t('common.ok') }], true);
          return false;
        }
        ui.toast(t('sync.allSyncedToast'));
        return true;
      };
      if (heavy) await confirmWifi(run);
      else await run();
    });

  /** A queued punch or training tapped: sent again on its own (a failed one too). */
  const retryJob = (job: SyncJob) =>
    once(async () => {
      if (!(await isNetworkAvailable())) return ui.toast(t('sync.offline'));
      await app.queue.retry(job.key);
      ui.showLoading(t('sync.pleaseWait'));
      const summary = await sendQueued(app, { force: true }).catch(() => null);
      ui.hideLoading();
      await loadJobs();
      const failed = [...(summary?.failed ?? []), ...(summary?.retrying ?? [])].find(j => j.key === job.key);
      if (failed) ui.toast(failed.lastError || t('sync.failed'), { long: true });
      else if (summary?.sent.some(j => j.key === job.key)) {
        markSynced();
        ui.toast(t('sync.submitted'));
      }
    });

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
                    <Text style={styles.lastText}>{syncedAt(lastSynced, new Date(), t, true)}</Text>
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
                onPress={() => once(() => syncRow(row))}
                testID={`sync-${row.kind}`}
              />
            ))}
            {jobs.map(job => (
              <SyncRow
                key={job.key}
                icon={job.kind === 'attendance' ? 'calendar' : 'users'}
                title={jobTitle(t, job)}
                subtitle={job.status === 'failed' || job.lastError ? job.lastError || t('sync.failed') : t('sync.detail.record')}
                status={job.status === 'failed' && !isStalled(job) ? 'failed' : 'queued'}
                onPress={() => retryJob(job)}
                testID={`sync-job-${job.kind}`}
              />
            ))}
            {failedJobs > 0 ? (
              <View style={[styles.note, { backgroundColor: C.dangerBg }]} testID="sync-failed-note">
                <ZIcon name="alert" size={18} color={C.danger} />
                <Text style={[styles.noteText, { color: C.dangerText }]}>{t(failedJobs === 1 ? 'sync.someFailed.one' : 'sync.someFailed.other', { Count: failedJobs })}</Text>
              </View>
            ) : null}
            {completed.map((p, i) => (
              <SyncRow
                key={`${p.parameterId}-${i}`}
                icon="clipboard"
                title={numbered(p)}
                subtitle={p.requirements ? t(p.requirements.length === 1 ? 'sync.param.questions.one' : 'sync.param.questions.other', { Count: p.requirements.length }) : t('sync.param.noQuestions')}
                status="queued"
                onPress={() => (pending.length > 0 ? ui.toast(t('sync.itemsAboveFirst'), { long: true }) : once(() => submitParam(p, true)))}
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
  status: 'queued' | 'synced' | 'failed';
  onPress?: () => void;
  testID: string;
}) {
  const t = useT();
  const queued = status !== 'synced';
  const failed = status === 'failed';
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
      <View style={[styles.chip, { backgroundColor: failed ? C.dangerBg : queued ? C.warningBg : C.successBg }]}>
        <Text style={[styles.chipText, { color: failed ? C.dangerText : queued ? C.warningText : C.successText }]}>
          {failed ? t('sync.failedChip') : queued ? t('sync.queued') : t('sync.synced')}
        </Text>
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
