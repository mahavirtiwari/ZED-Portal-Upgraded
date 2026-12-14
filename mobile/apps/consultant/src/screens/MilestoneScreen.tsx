import React, { useCallback, useEffect, useState } from 'react';
import { Linking, Pressable, StyleSheet, Text, View } from 'react-native';
import { useBackHandler, useFocusEffect, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { isLoggedOutToday, openPairToday } from '../attendance';
import { newAssessmentRequest } from '../flows/submissions';
import { milestoneSections, shownStatus, type Section, type SectionId } from '../milestone';
import {
  allowCloseMeetingCapturing,
  COMPLETED_TEXT,
  EVIDENCE_SITE_TOUR,
  hasSitePhotos,
  IN_PROGRESS_TEXT,
  isFirstMilestone,
  isSecondMilestone,
  isSiteTourMilestone,
  isFourthMilestone,
  isLead,
  Status,
  type ParametersModule,
} from '../models';
import { formatDate, formatRange, milestoneLabel, scheduledAhead } from '../portfolio';
import { sectionsOf, tourCounts, tourShortfall } from '../siteTour';
import { Avatar, Badge, C, Card, HeroHeader, LevelBadge, ListRow, Page, ProgressBar, SectionLabel, useBottomInset, z, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { openMap } from './assessmentActions';
import { checkAutoTime, MILLIS_PER_DAY, saDateOf, stripTimeFromDate } from './common';

const ICONS: Record<SectionId, IconName> = {
  'parameter-allocation': 'edit',
  attendance: 'calendar',
  'site-photos': 'image',
  'open-meeting': 'users',
  'site-tour': 'map-pin',
  'training-on-zed': 'document',
  'diagnostic-study': 'search',
  'basic-info': 'edit',
  'handholding-action-plan': 'clipboard',
  'technology-intervention': 'settings',
  'training-on-handholding': 'document',
  'progress-review': 'clipboard',
  'owner-video': 'video',
  'closing-meeting': 'flag',
  'technology-upgradation': 'shield',
  'final-submission': 'check',
  'sync-data': 'sync',
};

/** The line under each section (app.consultant.milestone.subtitle.<section>). */
const subtitles = (t: T): Record<SectionId, string> => ({
  'parameter-allocation': t('milestone.subtitle.parameterAllocation'),
  attendance: t('milestone.subtitle.attendance'),
  'site-photos': t('milestone.subtitle.sitePhotos'),
  'open-meeting': t('milestone.subtitle.openMeeting'),
  'site-tour': t('milestone.subtitle.siteTour'),
  'training-on-zed': t('milestone.subtitle.trainingOnZed'),
  'diagnostic-study': t('milestone.subtitle.diagnosticStudy'),
  'basic-info': t('milestone.subtitle.basicInfo'),
  'handholding-action-plan': t('milestone.subtitle.handholdingActionPlan'),
  'technology-intervention': t('milestone.subtitle.technologyIntervention'),
  'training-on-handholding': t('milestone.subtitle.trainingOnHandholding'),
  'progress-review': t('milestone.subtitle.progressReview'),
  'owner-video': t('milestone.subtitle.ownerVideo'),
  'closing-meeting': t('milestone.subtitle.closingMeeting'),
  'technology-upgradation': t('milestone.subtitle.technologyUpgradation'),
  'final-submission': t('milestone.subtitle.finalSubmission'),
  'sync-data': t('milestone.subtitle.syncData'),
});

/**
 * Milestone home (redesign 01): the unit (CompanyProfileActivity) and the milestone's sections (AssessmentOptionsActivity)
 * on one page. Every check of the two legacy screens stays, in the same order: the SA date window when opened; then for
 * each section the allocation (lead: Parameter Allocation, co-consultant: waiting), the SA date, today's punch-in
 * (except milestone 4) and the opening meeting, and each section's own rule. The attendance opens by itself once per
 * visit when today's punch-in is missing, as the legacy dashboard did.
 */
/** A milestone section's title as the Admin set it (milestone.section.*; milestone.ts keeps the standard names). */
const SECTION_KEYS: Record<string, string> = {
  'parameter-allocation': 'parameterAllocation',
  attendance: 'attendance',
  'site-photos': 'sitePhotos',
  'open-meeting': 'openingMeeting',
  'site-tour': 'siteTour',
  'training-on-zed': 'trainingOnZed',
  'diagnostic-study': 'diagnosticStudy',
  'basic-info': 'basicInfo',
  'handholding-action-plan': 'handholdingActionPlan',
  'technology-intervention': 'technologyIntervention',
  'training-on-handholding': 'trainingOnHandholding',
  'owner-video': 'ownerVideo',
  'closing-meeting': 'closingMeeting',
  'technology-upgradation': 'technologyUpgradation',
  'sync-data': 'syncData',
  'final-submission': 'finalSubmission',
};
function sectionLabel(t: T, s: Section): string {
  if (s.id === 'progress-review') return t(s.label === 'Progress Review 2' ? 'milestone.section.progressReview2' : 'milestone.section.progressReview1');
  const key = SECTION_KEYS[s.id];
  return key ? t('milestone.section.' + key) : s.label;
}

export function MilestoneScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const { params } = useRoute<{ userType?: number | null; allottedParamsAvailable?: boolean }>();
  const d = app.details!;
  const profile = d.companyProfile ?? null;
  // The intent extra USER_TYPE is missing after an offline sign-in: the legacy default was 1.
  const userType = params.userType ?? (d.userType || 1);
  const lead = isLead(d);
  const m1 = isFirstMilestone(d);
  const m2 = isSecondMilestone(d);
  const m4 = isFourthMilestone(d);
  /** Milestones 2 and 3 list Parameter Allocation and Sync Data among their sections (2026-12-01). */
  const listed = m2 || d.milestone === 3;
  const available = (userType === 1 || userType === 2) && !!d.allottedParameters?.length;
  const summary = app.assessments.find(a => a.zedId === app.zedId && (!a.certificationType || a.certificationType === d.certificationType));
  const [sitePhotosDone, setSitePhotosDone] = useState(false);
  /** Milestone 2's Sync Data section: whether the phone holds work the server does not have (unknown until read). */
  const [unsynced, setUnsynced] = useState<boolean | undefined>(undefined);

  const leave = (extra?: Record<string, unknown>) => {
    app.closeAssessment();
    if (!extra && nav.canGoBack()) nav.pop();
    else nav.reset([{ name: 'Home', params: extra }]);
  };

  useBackHandler(() => {
    leave();
    return true;
  });

  useEffect(() => {
    if (!profile) {
      ui.toast(t('milestone.profileMissing'));
      leave();
      return;
    }
    // checkSaTime: only when the parameters are there.
    if (available && profile.saDate != null) {
      if (!checkAutoTime(ui, t, () => leave())) return;
      const date = saDateOf(profile.saDate);
      if (date && date.getTime() - Date.now() > 0 && Math.abs(date.getTime() - Date.now()) > 2 * MILLIS_PER_DAY) leave({ saDateDue: true });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  /**
   * M4 needs no attendance. 2026-12-04 (the product owner: "I am able to capture the data after punch out"): the sections are
   * open only while punched in (today's last pair still open), as in ZED SA; after a punch out they lock until the next punch in.
   */
  const attendanceTaken = () => m4 || openPairToday(d.attendanceData) != null;
  const punchedOut = () => !m4 && isLoggedOutToday(d.attendanceData);

  // onResume: the site photos' status is read again. 2026-12-04 (the user, as in ZED SA): the attendance no longer opens by
  // itself without today's punch-in; it opens from its row, and the sections show "punch in first" until then.
  useFocusEffect(
    useCallback(() => {
      app.store
        .meeting(app.userId, true)
        .then(r => setSitePhotosDone(hasSitePhotos(r)))
        .catch(() => setSitePhotosDone(false));
      if (listed) {
        app
          .hasUnsyncedWork(app.zedId)
          .then(setUnsynced)
          .catch(() => setUnsynced(true));
      }
      // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []),
  );

  if (!profile) return null;

  /** checkSaTimeForStartAssessement */
  const checkSaTimeForStart = (): boolean => {
    if (!checkAutoTime(ui, t, () => leave())) return false;
    const date = saDateOf(profile.saDate);
    if (!date) return false;
    if (Date.now() - date.getTime() < 0) {
      ui.showAlert(t('milestone.startOnSaDate'));
      return false;
    }
    return true;
  };

  /** startAllocation (CompanyProfileActivity): the allocation first (not for milestone 4), then the SA date. */
  const allocationReady = (): boolean => {
    if (!m4) {
      if (userType === 1 && !available) {
        if (d.inputParameters?.length) nav.push('Allocation');
        else ui.showAlert(t('milestone.noParameters'));
        return false;
      }
      if (!available) {
        nav.push('Alert', { allocationPending: true });
        return false;
      }
    }
    return checkSaTimeForStart();
  };

  /** The checks every section but the attendance starts with (AssessmentOptionsActivity). */
  // 2026-12-14 (the user): nothing starts before the milestone's scheduled date (the allotment's start date); the server
  // refuses the punch-in and the opening meeting too (ScheduledStart).
  const scheduledFor = !m4 && !d.isOpenMeetingSubmitted && scheduledAhead(summary?.assessmentDate) ? formatDate(summary?.assessmentDate) : null;
  const step = (action: () => void | Promise<void>, needsOpenMeeting = true) => () => {
    if (!allocationReady()) return;
    if (!attendanceTaken()) return ui.snackbar(punchedOut() ? t('messages.punchedOut') : t('messages.attendanceAlert'));
    if (needsOpenMeeting && !d.isOpenMeetingSubmitted) return ui.snackbar(t('messages.openingMeetingPending'));
    return action();
  };
  /** The closing meeting and final submission had no punch-in check on the legacy dashboard. */
  const afterAllocation = (action: () => void | Promise<void>) => () => {
    if (!allocationReady()) return;
    return action();
  };
  const module = (m: ParametersModule) => step(() => nav.push('Module', { module: m }));

  /**
   * 2026-12-04 (the user, as in ZED SA): the lead may allocate again until the opening meeting (the server sends every
   * parameter with its consultant then), also after Clear data of the allocation.
   */
  const canReallocate = !m4 && lead && userType === 1 && available && !d.isOpenMeetingSubmitted && !!d.inputParameters?.length;

  /** The allocation itself (lead): opens it while pending or while it can still change, else says it is done. */
  const allocation = () => {
    if (canReallocate) return nav.push('Allocation', { reallocate: true });
    if (allocationReady()) ui.toast(t('milestone.allocated'));
  };

  const actions: Record<SectionId, () => void> = {
    'parameter-allocation': allocation,
    attendance: afterAllocation(() => nav.push('Attendance')),
    'site-photos': step(() => nav.push('SiteImages'), false),
    'open-meeting': step(async () => {
      if (!hasSitePhotos(await app.store.meeting(app.userId, true))) return ui.toast(t('milestone.captureSitePhotos'));
      nav.push('Meeting');
    }, false),
    // 2026-12-01: the lead's only (the section is not listed for a co-consultant).
    'site-tour': step(() => {
      if (d.isOpenMeetingSubmitted) nav.push('SiteTour');
      else ui.snackbar(t('messages.openingMeetingPending'));
    }, false),
    'training-on-zed': step(() => nav.push('Training', { handholding: false })),
    'diagnostic-study': module('baselineDiagnostic'),
    'basic-info': step(() => nav.push('BasicInformation')),
    'handholding-action-plan': module('handholdingActionPlan'),
    'technology-intervention': module('technologyIntervention'),
    'training-on-handholding': step(() => nav.push('Training', { handholding: true })),
    'progress-review': module('progressReview'),
    'owner-video': step(() => nav.push('OwnerVideo')),
    'closing-meeting': afterAllocation(async () => {
      if (!allowCloseMeetingCapturing(d)) return ui.showAlert(t('milestone.completeAllSections'));
      // V4: in a site tour milestone (1, and 3 since 2026-12-01) every site tour section needs its minimum (Admin → Site
      // Tour Sections); the server checks it again with the team's photos as stored for that milestone.
      if (isSiteTourMilestone(d)) {
        const sections = sectionsOf(d);
        const short = tourShortfall(t, sections, tourCounts(sections, await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR), d.isSiteTourSubmitted));
        if (short) return ui.showAlert(short);
      }
      nav.push('Meeting', { isCloseMeeting: true });
    }),
    'technology-upgradation': step(() => {
      if (d.technologyUpgradationStatus === Status.SUBMITTED) return ui.snackbar(t('milestone.tuAlreadySubmitted'));
      nav.push('TechnologyUpgradation');
    }),
    'final-submission': afterAllocation(() => {
      if (!allowCloseMeetingCapturing(d)) return ui.showAlert(t('milestone.completeAllSections'));
      nav.push('FinalComments', { finalSubmission: true, closeMeetingData: newAssessmentRequest(app) });
    }),
    'sync-data': afterAllocation(() => nav.push('SubmitParameters')),
  };

  const SUBTITLES = subtitles(t);
  const sections = milestoneSections(d, sitePhotosDone, { unsynced });
  const done = sections.filter(s => shownStatus(s.status) === COMPLETED_TEXT).length;
  const ratio = sections.length ? done / sections.length : 0;
  const allocationLock = !m4 && !available ? (userType === 1 ? t('milestone.lock.allocation') : t('milestone.lock.waitingForLead')) : null;
  const lockOf = (s: Section): string | null => {
    if (s.submitted || s.id === 'parameter-allocation') return null;
    if (allocationLock) return allocationLock;
    if (scheduledFor && s.id !== 'sync-data') return t('milestone.lock.scheduled', { Date: scheduledFor });
    if (s.id === 'attendance' || s.id === 'closing-meeting' || s.id === 'final-submission' || s.id === 'sync-data') return null;
    if (!attendanceTaken()) return punchedOut() ? t('milestone.lock.punchedOut') : t('milestone.lock.punchIn');
    const needsMeeting = !['site-photos', 'open-meeting', 'site-tour'].includes(s.id);
    if (needsMeeting && !d.isOpenMeetingSubmitted) return t('milestone.lock.openingMeeting');
    return null;
  };
  const badgeOf = (s: Section) => {
    const status = shownStatus(s.status);
    if (status === COMPLETED_TEXT) return <Badge label={t('milestone.status.completed')} tone="success" small />;
    if (status === IN_PROGRESS_TEXT) return <Badge label={t('milestone.status.inProgress')} tone="warning" small />;
    return <Badge label={t('milestone.status.pending')} tone="neutral" small />;
  };

  const address = profile.unitAddress ?? summary?.address ?? '';
  // The legacy row showed the plant address and opened the map with the unit address.
  const plant = profile.address?.trim() ? profile.address : null;
  const spoc = summary?.spoc;
  const email = spoc?.email ?? (profile.email?.trim() ? profile.email : null);
  const phone = spoc?.phone ?? (profile.phone?.trim() ? profile.phone : null);
  // 2026-12-04 (the user: "In scheduled please show the date range ... BDS and HAP range is now not there"): Scheduled is
  // the visit's range chosen at the allotment (BDS from / to), else the visit date; the separate BDS and HAP rows are gone.
  const scheduled =
    formatRange(profile.bdsFromDate, profile.bdsToDate) ||
    formatRange(summary?.visitFromDate, summary?.visitToDate) ||
    formatDate(profile.saDate) ||
    stripTimeFromDate(profile.saDate ?? '');
  const sector = profile.sectorName != null ? (profile.sectorId != null ? `${profile.sectorId}. ${profile.sectorName}` : profile.sectorName) : null;
  const place = [profile.districtName, profile.stateName, profile.pincode].filter(x => !!x && String(x).trim()).join(', ');
  // 2026-11-15: UnitAddress glues district, state and PIN to the address ("GunturGUNTURANDHRA PRADESH522001"): the header
  // shows the plant address and the place with commas when the profile has them.
  const headerAddress = plant && place ? `${plant.trim().replace(/[\s,]+$/, '')}, ${place}` : address;

  return (
    <Page testID="assessment-options">
      <HeroHeader title={profile.msmeName ?? summary?.enterpriseName ?? app.zedId} subtitle={app.zedId} onBack={() => leave()} />
      {/* 2026-12-04: the last card scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} testID="company-profile">
        <Card>
          <View style={z.rowBetween}>
            <Text style={z.idText} testID="profile-zed-id">
              {profile.zedId ?? app.zedId}
            </Text>
            <Badge label={milestoneLabel(d.milestone, t)} tone="warning" small />
          </View>
          <Text style={[z.h2, { marginTop: 8 }]} testID="profile-msme-name">
            {profile.msmeName}
          </Text>
          {headerAddress ? <Text style={[z.muted, { marginTop: 2 }]} testID="profile-header-address">{headerAddress}</Text> : null}
          <View style={st.divider} />
          <View style={z.rowBetween}>
            <Text style={st.overline}>{t('milestone.progressHeading')}</Text>
            <Text style={z.title}>{`${Math.round(ratio * 100)}%`}</Text>
          </View>
          <View style={{ marginVertical: 8 }}>
            <ProgressBar value={ratio} />
          </View>
          <Text style={z.muted} testID="milestone-progress">{t('milestone.progress', { Done: done, Total: sections.length })}</Text>
        </Card>

        <SectionLabel label={t('milestone.schedule.heading')} />
        <Card style={{ paddingVertical: 4 }}>
          <InfoRow icon="calendar" label={t('milestone.schedule.date')} value={scheduled} testID="profile-sa-date" />
          {address ? (
            <InfoRow
              icon="map-pin"
              iconColor={C.danger}
              label={t('milestone.schedule.address')}
              value={plant || address}
              link
              last
              onPress={() => openMap(ui, t, address, summary?.latitude, summary?.longitude)}
              testID="profile-unit-address"
            />
          ) : null}
        </Card>

        {spoc?.name || email || phone ? (
          <>
            <SectionLabel label={t('milestone.spoc.heading')} />
            <Card>
              {spoc?.name ? (
                <View style={[z.rowCenter, { marginBottom: 12 }]}>
                  <Avatar name={spoc.name} size={48} />
                  <View style={{ marginLeft: 12, flex: 1 }}>
                    <Text style={z.title}>{spoc.name}</Text>
                    {spoc.designation ? <Text style={z.sub}>{spoc.designation}</Text> : null}
                  </View>
                </View>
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

        <SectionLabel label={t('milestone.unit.heading')} />
        <Card style={{ paddingVertical: 4 }}>
          {sector ? <InfoRow icon="clipboard" label={t('milestone.unit.sector')} value={sector} testID="profile-sector" /> : null}
          <View style={[st.info, st.infoDivider]}>
            <ZIcon name="shield" size={18} color={C.primary} />
            <View style={{ flex: 1, marginLeft: 12 }}>
              <Text style={z.muted}>{t('milestone.unit.level')}</Text>
              <View style={{ flexDirection: 'row', marginTop: 4 }}>
                <LevelBadge certification={d.certificationType} small />
              </View>
            </View>
          </View>
          {profile.osaScore || profile.daScore ? (
            <InfoRow icon="document" label={t('milestone.unit.scores')} value={[profile.osaScore ?? '–', profile.daScore ?? '–'].join(' / ')} testID="profile-scores" />
          ) : null}
          {place ? <InfoRow icon="map-pin" iconColor={C.danger} label={t('milestone.unit.place')} value={place} last testID="profile-place" /> : null}
        </Card>

        <SectionLabel label={t('milestone.sections.heading')} />
        <Card style={{ paddingVertical: 4 }}>
          {/* Milestones 2 and 3 have Parameter Allocation and Sync Data among their sections (2026-12-01). */}
          {m4 || listed ? null : (
            <ListRow
              icon="edit"
              title={t('milestone.sections.parameterAllocation')}
              subtitle={canReallocate ? t('milestone.subtitle.parameterReallocation') : lead ? SUBTITLES['parameter-allocation'] : t('milestone.subtitle.parameterAllocationCo')}
              badge={available ? <Badge label={t('milestone.status.completed')} tone="success" small /> : null}
              onPress={allocation}
              testID="start-alloc-button"
            />
          )}
          {sections.map((s, i) => (
            <ListRow
              key={s.id}
              icon={ICONS[s.id]}
              title={sectionLabel(t, s)}
              subtitle={s.id === 'parameter-allocation' && canReallocate ? t('milestone.subtitle.parameterReallocation') : SUBTITLES[s.id]}
              badge={s.submitted || (s.id !== 'closing-meeting' && s.id !== 'final-submission') ? badgeOf(s) : null}
              locked={lockOf(s)}
              onPress={
                s.submitted
                  ? () => ui.snackbar(t('milestone.alreadySubmitted'))
                  : scheduledFor && s.id !== 'sync-data'
                    ? () => ui.showAlert(t('milestone.scheduledAlert', { Date: scheduledFor }))
                    : actions[s.id]
              }
              last={listed && i === sections.length - 1}
              testID={`option-${s.id}`}
            />
          ))}
          {/* Clear Data is on the case's card (dashboard and case list). */}
          {listed ? null : <ListRow icon="sync" title={t('milestone.sections.syncData')} subtitle={SUBTITLES['sync-data']} onPress={actions['sync-data']} last testID="option-sync-data" />}
        </Card>
      </ZScroll>
    </Page>
  );
}

function InfoRow({
  icon,
  iconColor,
  label,
  value,
  link,
  last,
  onPress,
  testID,
}: {
  icon: IconName;
  /** 2026-12-04: the location pins are red (the user). */
  iconColor?: string;
  label: string;
  value: string;
  link?: boolean;
  last?: boolean;
  onPress?: () => void;
  testID?: string;
}) {
  return (
    <Pressable style={[st.info, !last && st.infoDivider]} onPress={onPress} disabled={!onPress} testID={testID}>
      <ZIcon name={icon} size={18} color={iconColor ?? C.primary} />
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
  const t = useT();
  return (
    <Pressable style={st.iconButton} onPress={onPress} testID={testID} accessibilityLabel={icon === 'mail' ? t('milestone.spoc.mail') : t('milestone.spoc.call')}>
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
