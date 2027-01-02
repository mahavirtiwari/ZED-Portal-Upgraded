import React, { useEffect, useState } from 'react';
import { Linking, Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkError, useBackHandler, useFocusEffect, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { isAttendanceTakenToday, isLoggedOutToday, latestEntry } from '../attendance';
import { clearMeetingDraft, newAssessmentRequest, sitePhotosDone } from '../flows/submissions';
import { areAllParametersCompletedOrSubmitted, COMPLETED, EVIDENCE_SITE_TOUR, IN_PROGRESS, isSaBasicInfoCompleted, isSaBasicInfoSubmitted, SUBMITTED } from '../models';
import { formatDate, formatRange, labelOf, progressOf, scheduledAhead, softToneOf, toneOf } from '../portfolio';
import { sectionsOf, siteTourAsked, takesSiteTour, tourCounts, tourShortfall } from '../siteTour';
import { Avatar, Badge, C, Card, HeroHeader, LevelBadge, levelOf, ListRow, Page, ProgressBar, SectionLabel, Strip, useBottomInset, z, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { openMap } from './assessmentActions';
import { SubmitButton } from './MeetingScreens';
import { checkAutoTime, MILLIS_PER_DAY, saDateOf } from './common';

/**
 * 07 Assessment Detail (redesign): the unit (CompanyProfileActivity) and its steps (AssessmentOptionsActivity) on one
 * page. Every check of the two legacy screens stays, in the same order: the SA date window when opened, the
 * allocation, the SA date, then today's punch-in for every step but Attendance, and each step's own rule.
 */
export function AssessmentDetailScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const t = useT();
  const nav = useNavigation();
  const { params } = useRoute<{ userType?: number | null; allottedParamsAvailable?: boolean }>();
  const d = app.details!;
  const profile = d.companyProfile ?? null;
  // The intent extra USER_TYPE is missing after an offline sign-in: the legacy default was 1.
  const userType = params.userType ?? (d.userType || 1);
  const lead = d.userType === 1;
  const hasParams = !!d.allottedParameters?.length;
  const available = (userType === 1 || userType === 2) && hasParams;
  const summary = app.assessments.find(a => a.zedId === app.zedId && (!a.certificationType || a.certificationType === d.certificationType));
  const toHome = (extra?: Record<string, unknown>) => {
    app.closeAssessment();
    nav.reset([{ name: 'Home', params: extra }]);
  };

  useBackHandler(() => {
    toHome();
    return true;
  });

  // 2026-12-29 (the user: "Lead can close the assessment through mobile app only after the submission of co-assessor"): asked from
  // the server when the screen opens and again when the closing meeting is tapped. 'offline': a case with a co-assessor that could not
  // be asked. An older server without the check, or any other failure, lets the lead go on: the closing itself checks it again.
  const [waitsForCo, setWaitsForCo] = useState(false);
  const hasCo = !!summary?.team?.some(m => m.userType === 2);
  const checkCo = async (): Promise<'ready' | 'offline' | { reason: string }> => {
    try {
      const r = await app.api.closeReadiness({ saId: app.saId, zedId: app.zedId, certificationType: d.certificationType ?? '' });
      const waits = r?.ready === false;
      setWaitsForCo(waits);
      return waits ? { reason: r.reason?.trim() || t('workspace.coNotSubmitted') } : 'ready';
    } catch (e) {
      return isNetworkError(e) && hasCo ? 'offline' : 'ready';
    }
  };
  useFocusEffect(() => {
    if (lead && hasParams && d.isOpenMeetingSubmitted && !d.isCloseMeetingSubmitted) checkCo().catch(() => undefined);
  });

  // Back from Site Photos (its draft) or another step: read the steps again.
  const [, setFocusTick] = useState(0);
  useFocusEffect(() => {
    setFocusTick(t => t + 1);
  });

  useEffect(() => {
    if (!profile) {
      ui.toast(t('case.profileMissing'));
      toHome();
      return;
    }
    // checkSaTime: only when the parameters are there.
    if (available && profile.saDate != null) {
      if (!checkAutoTime(ui, t, () => toHome())) return;
      const date = saDateOf(profile.saDate);
      if (date && date.getTime() - Date.now() > 0 && Math.abs(date.getTime() - Date.now()) > 2 * MILLIS_PER_DAY) toHome({ saDateDue: true });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  if (!profile) return null;

  /** checkSaTimeForStartAssessement */
  const checkSaTimeForStart = (): boolean => {
    if (!checkAutoTime(ui, t, () => toHome())) return false;
    const date = saDateOf(profile.saDate);
    if (!date) return false;
    if (Date.now() - date.getTime() < 0) {
      ui.showAlert(t('workspace.notSaDate'));
      return false;
    }
    return true;
  };

  /** The legacy "Start Allocation" / "Proceed" button: allocation first, then the SA date. */
  const allocationReady = (): boolean => {
    if (userType === 1 && !available) {
      if (d.inputParameters?.length) nav.push('Allocation');
      else ui.showAlert(t('workspace.noParameters'));
      return false;
    }
    if (!available) {
      nav.push('Alert', { allocationPending: true });
      return false;
    }
    return checkSaTimeForStart();
  };

  /** onClick of AssessmentOptionsActivity: every step but Attendance needs today's punch-in and no punch-out. */
  const step = (action: () => void) => () => {
    if (!allocationReady()) return;
    if (!isAttendanceTakenToday(d.attendanceData)) return ui.snackbar(t('workspace.attendanceNeeded'));
    if (isLoggedOutToday(d.attendanceData)) return ui.snackbar(t('workspace.punchedOut'));
    action();
  };

  const started = (d.allottedParameters ?? []).some(p => p && (p.status === IN_PROGRESS || p.status === COMPLETED || p.status === SUBMITTED));
  const allDone = areAllParametersCompletedOrSubmitted(d) && hasParams;

  // 2026-12-02: the lead may allocate again until the opening meeting (the server has every parameter with its assessor).
  const canReallocate = lead && available && !d.isOpenMeetingSubmitted && !!d.inputParameters?.length;

  const allocation = () => {
    if (canReallocate) return nav.push('Allocation', { reallocate: true });
    if (!allocationReady()) return;
    const latest = d.attendanceData ? latestEntry(d.attendanceData) : null;
    // CompanyProfileActivity: "Proceed" opened the attendance first when the last entry is no punch-in.
    if (latest == null || latest.attendanceType !== 'LOGIN') nav.push('Attendance');
    else ui.toast(t('workspace.allocated'));
  };

  // 2026-12-03: the site tour is the lead's only (takesSiteTour); a co-assessor is told so.
  const tourByMe = takesSiteTour(d);
  // 2026-12-18: a level the Admin ticked no site tour section for has no site tour (siteTourAsked); its closing meeting goes ahead.
  const tourAsked = siteTourAsked(d);
  const siteTour = !tourAsked
    ? () => ui.toast(t('workspace.siteTourNotRequired'))
    : tourByMe
    ? step(() => {
        if (d.isOpenMeetingSubmitted) nav.push('SiteTour');
        else ui.toast(t('workspace.openMeetingForTour'));
      })
    : () => ui.toast(t('workspace.siteTourLeadOnly'));

  // 2026-12-02 (07): Site Photos is its own step; the Opening Meeting opens with the photos kept in its draft.
  const sitePhotos = step(() => nav.push('SiteImages'));

  const openMeeting = step(() => {
    if (!sitePhotosDone(app)) return ui.toast(t('workspace.sitePhotosNeeded'));
    nav.push('Meeting', { fromSiteImages: true });
  });

  const startAssessment = step(() => {
    if (!d.isOpenMeetingSubmitted && lead) return ui.toast(t('workspace.openMeetingForAssessment'));
    // Redesign: no separate selfie on site; the punch-in of the attendance carries the assessor's selfie.
    nav.push('ParametersPager');
  });

  const closeMeeting = step(() => {
    if (!areAllParametersCompletedOrSubmitted(d)) return ui.showAlert(t('workspace.completeToClose'));
    if (!d.allowFinalSubmit && !isSaBasicInfoCompleted(d)) return ui.showAlert(t('workspace.basicInfoToClose'));
    // V4: every site tour section has its minimum (Admin → Site Tour Sections); the server checks it again with the team's
    // photos as stored.
    app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR).then(local => {
      const sections = sectionsOf(d);
      const short = tourShortfall(t, sections, tourCounts(sections, local, d.isSiteTourSubmitted));
      if (short) return ui.showAlert(short);
      ui.showLoading();
      checkCo().then(co => {
        ui.hideLoading();
        if (co === 'offline') return ui.showAlert(t('workspace.coCheckOffline'));
        if (co !== 'ready') return ui.showAlert(co.reason);
        clearMeetingDraft(app);
        nav.push('Meeting', { isCloseMeeting: true });
      });
    });
  });

  const finalSubmission = step(() => {
    if (!areAllParametersCompletedOrSubmitted(d)) return ui.showAlert(t('workspace.completeToFinal'));
    nav.push('FinalComments', { finalSubmission: true, closeMeetingData: newAssessmentRequest(app) });
  });

  const progress = progressOf(d);
  const serverStage = summary?.stage ?? (started ? 'inProgress' : 'scheduled');
  const stage = serverStage === 'scheduled' && progress.done > 0 ? 'inProgress' : serverStage;
  const shownStatus = summary && stage === serverStage ? labelOf(summary, t) : labelOf({ stage }, t);
  const level = levelOf(d.certificationType)?.label ?? d.certificationType ?? '';
  const address = profile.unitAddress ?? summary?.address ?? '';
  const spoc = summary?.spoc;
  const spocName = spoc?.name ?? null;
  const email = spoc?.email ?? (profile.email?.trim() ? profile.email : null);
  const phone = spoc?.phone ?? (profile.phone?.trim() ? profile.phone : null);
  const attendanceToday = isAttendanceTakenToday(d.attendanceData);
  const meetingLock = lead && !d.isOpenMeetingSubmitted ? t('workspace.lock.openingMeeting') : null;
  const allocationLock = !available ? (userType === 1 ? t('workspace.lock.allocateFirst') : t('workspace.lock.waitingForLead')) : null;
  // 2026-12-14 (the user): nothing starts before the visit's scheduled date; the server refuses the punch-in and the opening
  // meeting too (ScheduledStart). Parameter allocation and sync stay open.
  const scheduledFor = !d.isOpenMeetingSubmitted && scheduledAhead(summary?.assessmentDate) ? formatDate(summary?.assessmentDate) : null;
  const scheduleLock = scheduledFor ? t('workspace.lock.scheduled', { Date: scheduledFor }) : null;
  const held = (action: (() => void) | undefined) => (scheduledFor && action ? () => ui.showAlert(t('workspace.scheduledAlert', { Date: scheduledFor })) : action);
  const photosDone = sitePhotosDone(app);
  // 07: soft chips, Completed green and In progress amber.
  const done = <Badge label={t('workspace.badge.completed')} tone="success" soft small />;
  const inProgress = <Badge label={t('workspace.badge.inProgress')} tone="warning" soft small />;

  return (
    <Page testID="assessment-options">
      <HeroHeader title={profile.msmeName ?? summary?.enterpriseName ?? app.zedId} subtitle={app.zedId} onBack={() => toHome()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} testID="company-profile">
        <Card>
          <View style={z.rowBetween}>
            <LevelBadge certification={d.certificationType} small />
            <Badge label={shownStatus} tone={softToneOf(stage) ?? toneOf(stage)} soft={!!softToneOf(stage)} small testID="detail-status" />
          </View>
          <Text style={[z.h2, { marginTop: 8 }]} testID="profile-msme-name">
            {profile.msmeName}
          </Text>
          {address ? <Text style={[z.muted, { marginTop: 2 }]}>{address}</Text> : null}
          <View style={st.divider} />
          <View style={z.rowBetween}>
            <Text style={st.overline}>{t('case.progressLabel')}</Text>
            <Text style={z.title}>{`${Math.round(progress.ratio * 100)}%`}</Text>
          </View>
          <View style={{ marginVertical: 8 }}>
            <ProgressBar value={progress.ratio} />
          </View>
          <Text style={z.muted}>{t('case.progressCount', { Done: progress.done, Total: progress.total, Parameters: progress.parameters })}</Text>
        </Card>

        <SectionLabel label={t('case.scheduleLabel')} />
        <Card style={{ paddingVertical: 4 }}>
          <InfoRow icon="calendar" label={t('case.info.scheduled')} value={summary ? formatRange(summary.assessmentDate, summary.assessmentEndDate) : formatDate(profile.saDate)} testID="profile-sa-date" />
          <InfoRow icon="shield" label={t('case.info.type')} value={t('case.info.typeValue', { Level: level, Parameters: progress.parameters, Requirements: progress.total })} />
          {profile.sectorName ? (
            <InfoRow icon="clipboard" label={t('case.info.sector')} value={profile.sectorId != null ? `${profile.sectorId}. ${profile.sectorName}` : profile.sectorName} />
          ) : null}
          {profile.osaScore || profile.daScore ? (
            <InfoRow icon="document" label={t('case.info.score')} value={[profile.osaScore ?? '–', profile.daScore ?? '–'].join(' / ')} />
          ) : null}
          {address ? (
            <InfoRow
              icon="map-pin"
              label={t('case.info.address')}
              value={address}
              link
              last
              onPress={() => openMap(ui, t, address, summary?.latitude, summary?.longitude)}
              testID="profile-unit-address"
            />
          ) : null}
        </Card>

        {spocName || email || phone ? (
          <>
            <SectionLabel label={t('case.spocLabel')} />
            <Card>
              {spocName ? (
                <>
                  <View style={z.rowCenter}>
                    <Avatar name={spocName} size={48} />
                    <View style={{ marginLeft: 12, flex: 1 }}>
                      <Text style={z.title}>{spocName}</Text>
                      {spoc?.designation ? <Text style={z.sub}>{spoc.designation}</Text> : null}
                    </View>
                  </View>
                  {/* 07: a separator between the SPOC and the contacts. */}
                  {email || phone ? <View style={st.divider} testID="spoc-divider" /> : null}
                </>
              ) : null}
              <View style={z.rowBetween}>
                <View style={{ flex: 1 }}>
                  {email ? <Contact icon="mail" text={email} testID="profile-email" /> : null}
                  {phone ? <Contact icon="phone" text={phone} testID="profile-phone" /> : null}
                </View>
                {email ? <IconButton icon="mail" onPress={() => Linking.openURL('mailto:' + email).catch(() => undefined)} testID="spoc-mail" /> : null}
                {phone ? <IconButton icon="phone" onPress={() => Linking.openURL('tel:' + phone).catch(() => undefined)} testID="spoc-call" /> : null}
              </View>
            </Card>
          </>
        ) : null}

        {d.reallocatedAway?.length ? (
          <Strip
            tone="warning"
            icon="info"
            title={t('case.reallocated.title')}
            text={t(d.reallocatedAway.length === 1 ? 'case.reallocated.text.one' : 'case.reallocated.text.other', { Parameters: d.reallocatedAway.join(', ') })}
          />
        ) : null}
        <SectionLabel label={t('workspace.label')} />
        {/* 07: the rows and their order as the design. */}
        <Card style={{ paddingVertical: 4 }}>
          <ListRow
            icon="edit"
            title={t('workspace.allocation.title')}
            subtitle={canReallocate ? t('workspace.allocation.reallocate') : lead ? t('workspace.allocation.lead') : t('workspace.allocation.co')}
            badge={available ? done : null}
            locked={lead && available && d.isOpenMeetingSubmitted ? t('workspace.allocation.lockedMeetingDone') : null}
            onPress={lead && available && d.isOpenMeetingSubmitted ? undefined : allocation}
            testID="start-alloc-button"
          />
          {/* 2027-01-02 (rule 73, approved design): what the unit filled, to read before the visit; open from the allotment on. */}
          {lead ? (
            <ListRow
              icon="eye"
              title={t('workspace.unitDetails.title')}
              subtitle={t('workspace.unitDetails.subtitle')}
              badge={<Badge label={t('workspace.unitDetails.badge')} tone="info" soft small />}
              onPress={() => nav.push('UnitDetails')}
              testID="option-unit-details"
            />
          ) : null}
          <ListRow
            icon="calendar"
            title={t('workspace.attendance.title')}
            subtitle={t('workspace.attendance.subtitle')}
            badge={attendanceToday ? <Badge label={t('workspace.attendance.punchedIn')} tone="success" soft small /> : null}
            locked={scheduleLock}
            onPress={held(() => nav.push('Attendance'))}
            testID="option-attendance"
          />
          {lead ? (
            <ListRow
              icon="camera"
              title={t('workspace.sitePhotos.title')}
              subtitle={t('workspace.sitePhotos.subtitle')}
              badge={photosDone ? done : null}
              locked={d.isOpenMeetingSubmitted ? null : allocationLock ?? scheduleLock}
              onPress={d.isOpenMeetingSubmitted ? undefined : held(sitePhotos)}
              testID="option-site-photos"
            />
          ) : null}
          {lead ? (
            <ListRow
              icon="users"
              title={t('workspace.openingMeeting.title')}
              subtitle={t('workspace.openingMeeting.subtitle')}
              badge={d.isOpenMeetingSubmitted ? done : photosDone ? inProgress : null}
              locked={d.isOpenMeetingSubmitted ? null : allocationLock ?? scheduleLock ?? (photosDone ? null : t('workspace.lock.sitePhotos'))}
              onPress={d.isOpenMeetingSubmitted ? undefined : held(openMeeting)}
              testID="option-open-meeting"
            />
          ) : null}
          <ListRow
            icon="image"
            title={t('workspace.siteTour.title')}
            subtitle={t('workspace.siteTour.subtitle')}
            badge={tourAsked && tourByMe && d.isSiteTourSubmitted ? done : null}
            locked={
              !tourAsked
                ? t('workspace.lock.siteTourNotRequired')
                : !tourByMe
                  ? t('workspace.lock.leadOnly')
                  : d.isSiteTourSubmitted
                    ? null
                    : allocationLock ?? scheduleLock ?? meetingLock
            }
            onPress={tourAsked && tourByMe && d.isSiteTourSubmitted ? undefined : held(siteTour)}
            testID="option-site-tour"
          />
          {lead ? (
            <ListRow
              icon="document"
              title={t('workspace.basicInfo.title')}
              subtitle={t('workspace.basicInfo.subtitle')}
              badge={isSaBasicInfoSubmitted(d) ? done : isSaBasicInfoCompleted(d) ? inProgress : null}
              locked={isSaBasicInfoSubmitted(d) ? null : allocationLock ?? scheduleLock ?? meetingLock}
              onPress={held(step(() => nav.push('BasicInformation')))}
              testID="option-basic-info"
            />
          ) : null}
          <ListRow
            icon="clipboard"
            title={t('workspace.checklist.title')}
            subtitle={t('workspace.checklist.subtitle')}
            badge={allDone ? done : started ? inProgress : null}
            locked={allocationLock ?? scheduleLock ?? meetingLock}
            onPress={held(startAssessment)}
            testID="option-start-assessment"
          />
          {lead ? (
            <ListRow
              icon="flag"
              title={t('workspace.closingMeeting.title')}
              subtitle={t('workspace.closingMeeting.subtitle')}
              badge={d.isCloseMeetingSubmitted ? done : null}
              locked={d.isCloseMeetingSubmitted ? null : allocationLock ?? meetingLock ?? (allDone ? (waitsForCo ? t('workspace.lock.waitingForCo') : null) : t('workspace.lock.completeParameters'))}
              onPress={d.isCloseMeetingSubmitted ? undefined : closeMeeting}
              testID="option-close-meeting"
            />
          ) : null}
          <ListRow icon="sync" title={t('workspace.sync.title')} subtitle={t('workspace.sync.subtitle')} locked={allocationLock} onPress={step(() => nav.push('SubmitParameters'))} testID="option-sync" last />
        </Card>
        {!lead && !d.isCloseMeetingSubmitted ? <SubmitButton title={t('workspace.finalSubmit')} ready={allDone} onPress={finalSubmission} testID="option-final-submission" /> : null}
      </ZScroll>
    </Page>
  );
}

function InfoRow({
  icon,
  label,
  value,
  link,
  last,
  onPress,
  testID,
}: {
  icon: IconName;
  label: string;
  value: string;
  link?: boolean;
  last?: boolean;
  onPress?: () => void;
  testID?: string;
}) {
  return (
    <Pressable style={[st.info, !last && st.infoDivider]} onPress={onPress} disabled={!onPress} testID={testID}>
      <ZIcon name={icon} size={18} color={C.primary} />
      <View style={{ flex: 1, marginLeft: 12 }}>
        <Text style={z.muted}>{label}</Text>
        <Text style={[z.body, { marginTop: 2 }, link && st.linkValue]}>{value}</Text>
      </View>
      {link ? <ZIcon name="chevron-right" size={18} color={C.primary} /> : null}
    </Pressable>
  );
}

function Contact({ icon, text, testID }: { icon: IconName; text: string; testID?: string }) {
  return (
    <View style={[z.rowCenter, { marginVertical: 3 }]}>
      <ZIcon name={icon} size={14} color={C.primary} />
      <Text style={[z.body, { marginLeft: 8, fontSize: 13 }]} testID={testID}>
        {text}
      </Text>
    </View>
  );
}

function IconButton({ icon, onPress, testID }: { icon: IconName; onPress: () => void; testID: string }) {
  return (
    <Pressable style={st.iconButton} onPress={onPress} testID={testID} accessibilityLabel={icon === 'mail' ? 'Email' : 'Call'}>
      <ZIcon name={icon} size={18} color={C.primary} />
    </Pressable>
  );
}

const st = StyleSheet.create({
  divider: { height: 1, backgroundColor: C.divider, marginVertical: 12 },
  overline: { fontSize: 11, fontWeight: '700', color: C.tSecondary, letterSpacing: 0.8 },
  info: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  infoDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  linkValue: { color: C.primaryDark, fontWeight: '700' },
  iconButton: { width: 40, height: 40, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginLeft: 8 },
});
