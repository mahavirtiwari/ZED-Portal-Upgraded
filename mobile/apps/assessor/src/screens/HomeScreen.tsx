import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Linking, Modal, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { htmlToPlain, isNetworkAvailable, useAppText, useBackHandler, useNavigation, useRoute, useUi, zedDevice, ZedTextInput } from '@zed/shared';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import type { AssessmentDetails } from '../models';
import {
  counts,
  formatDate,
  formatRange,
  keyOf,
  labelOf,
  levelFilters,
  matches,
  memberRole,
  nameOf,
  placeOf,
  progressOf,
  roleOf,
  toneOf,
  type AssessmentSummary,
  type ReportSummary,
  type TeamMember,
} from '../portfolio';
import { Avatar, Badge, BottomTabs, C, Card, Chip, EmptyState, GradientFill, HeroHeader, LevelBadge, ListRow, Page, PlainHeader, ProgressBar, SectionLabel, Sheet, z, ZButton, ZIcon, ZScroll, type IconName, type TabKey } from '../ui/zed';
import { viewAssessment } from './assessmentActions';
import { ClearDataSheet } from './ClearDataSheet';
import { SchemeVisitsHomeCard } from './SchemeVisitScreens';
import { BronzeCasesSection } from '../bronze/BronzeSurveillance';
import { showExitAlert } from './common';

/** The units kept on the phone (their AssessorData rows), for the progress and "Clear data". */
function useStored(app: SaApp, list: AssessmentSummary[], revision: number) {
  const [stored, setStored] = useState<Record<string, AssessmentDetails>>({});
  useEffect(() => {
    let alive = true;
    (async () => {
      const out: Record<string, AssessmentDetails> = {};
      for (const a of list) {
        const d = await app.storedAssessment(a.zedId);
        if (d) out[a.zedId] = d;
      }
      if (alive) setStored(out);
    })().catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [app, list, revision]);
  return stored;
}

/** The stage shown: the server's, "in progress" once work was done on the phone for a scheduled one. */
function stageOf(a: AssessmentSummary, d: AssessmentDetails | undefined): string {
  const stage = a.stage ?? 'scheduled';
  return stage === 'scheduled' && d && progressOf(d).done > 0 ? 'inProgress' : stage;
}

const statusLabel = (a: AssessmentSummary, d: AssessmentDetails | undefined) => {
  const stage = stageOf(a, d);
  return stage === (a.stage ?? 'scheduled') ? labelOf(a) : labelOf({ stage });
};

/** New (redesign): Home, Assessments, Reports and Profile behind the bottom tabs. */
export function HomeScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ tab?: TabKey; saDateDue?: boolean }>();
  const windowNote = useAppText('app.assessor.login.windowNote');
  const [tab, setTab] = useState<TabKey>(params.tab ?? 'home');
  const [refreshing, setRefreshing] = useState(false);
  const [cleaned, setCleaned] = useState(0);
  /** 2026-11-18: the assessment whose Clear data sheet is open (section by section). */
  const [clearing, setClearing] = useState<AssessmentSummary | null>(null);
  const stored = useStored(app, app.assessments, cleaned);

  useBackHandler(() => {
    if (tab !== 'home') setTab('home');
    else showExitAlert(ui);
    return true;
  });

  const refresh = useCallback(async () => {
    if (!(await isNetworkAvailable())) return;
    // 2026-11-21: scheme visits are on the main host (not asked for an assessor signed in on the surveillance host only).
    const schemes = app.surveillanceOnly ? Promise.resolve(false) : app.schemes.refreshList();
    await Promise.all([app.refreshAssessments(), app.refreshNotifications(), app.refreshReports(), schemes].map(p => p.catch(() => undefined)));
  }, [app]);

  useEffect(() => {
    refresh();
  }, [refresh]);

  // An assessment opened more than 2 days before its SA date comes back here with the window note (was the login).
  useEffect(() => {
    if (params.saDateDue && windowNote) ui.alert(null, htmlToPlain(windowNote.html), [{ text: 'OK' }], false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [params.saDateDue]);

  const onRefresh = async () => {
    setRefreshing(true);
    try {
      await refresh();
      setCleaned(c => c + 1);
    } finally {
      setRefreshing(false);
    }
  };

  const view = (a: AssessmentSummary) => viewAssessment(app, ui, nav, a);
  const clean = (a: AssessmentSummary) => setClearing(a);
  const refreshControl = <RefreshControl refreshing={refreshing} onRefresh={onRefresh} colors={[C.primary]} />;

  return (
    <Page testID="home">
      <View style={{ flex: 1 }}>
        {tab === 'home' ? <Dashboard stored={stored} onView={view} onClean={clean} onTab={setTab} refreshControl={refreshControl} /> : null}
        {tab === 'assessments' ? <AssessmentList stored={stored} onView={view} onClean={clean} refreshControl={refreshControl} /> : null}
        {tab === 'reports' ? <Reports refreshControl={refreshControl} /> : null}
        {tab === 'profile' ? <ProfileHome /> : null}
      </View>
      <BottomTabs active={tab} onChange={setTab} />
      {clearing ? <ClearDataSheet a={clearing} onClose={() => setClearing(null)} onCleared={() => setCleaned(c => c + 1)} /> : null}
    </Page>
  );
}

type ListProps = {
  stored: Record<string, AssessmentDetails>;
  onView: (a: AssessmentSummary) => void;
  onClean: (a: AssessmentSummary) => void;
  refreshControl: React.ReactElement<React.ComponentProps<typeof RefreshControl>>;
};

// ------------------------------------------------------------------ 04 Dashboard

function Dashboard({ stored, onView, onClean, onTab, refreshControl }: ListProps & { onTab: (t: TabKey) => void }) {
  const app = useSa();
  const nav = useNavigation();
  const [team, setTeam] = useState<AssessmentSummary | null>(null);
  const me = app.assessor;
  const list = app.assessments;
  const n = counts(list.map(a => ({ stage: stageOf(a, stored[a.zedId]) })));
  const byDate = (x: AssessmentSummary, y: AssessmentSummary) => (x.assessmentDate ?? '').localeCompare(y.assessmentDate ?? '');
  const next = list.filter(a => stageOf(a, stored[a.zedId]) === 'scheduled').sort(byDate)[0];
  const ongoing = list.filter(a => stageOf(a, stored[a.zedId]) === 'inProgress');
  const lead = list.some(a => a.userType === 1);
  const empty = list.length === 0 && app.bronzeCases.length === 0;
  const insets = useSafeAreaInsets();

  return (
    <View style={{ flex: 1 }}>
      <View style={[st.dashHero, { paddingTop: insets.top + 14 }]} testID="dashboard-header">
        <GradientFill />
        <View style={z.rowBetween}>
          <View style={{ flex: 1 }}>
            <Text style={st.welcome}>Welcome back,</Text>
            <Text style={st.dashName} numberOfLines={1} testID="header-title">
              {me?.name || me?.assessorId || ''}
            </Text>
            <Text style={st.heroMeta}>{[lead ? 'Lead Assessor' : list.length ? 'Assessor' : '', me?.assessorId].filter(Boolean).join(' · ')}</Text>
          </View>
          <Pressable style={st.bell} onPress={() => nav.push('Notifications')} testID="header-bell" accessibilityLabel="Notifications">
            <ZIcon name="bell" size={26} color={C.tInverse} />
            {app.unreadCount > 0 ? (
              <View style={st.bellDot}>
                <Text style={st.bellDotText}>{app.unreadCount > 9 ? '9+' : app.unreadCount}</Text>
              </View>
            ) : null}
          </Pressable>
        </View>
        <View style={st.stats}>
          {(
            [
              ['TOTAL', n.total],
              ['UPCOMING', n.upcoming],
              ['ONGOING', n.ongoing],
              ['SUBMITTED', n.submitted],
            ] as const
          ).map(([label, value]) => (
            <View key={label} style={st.stat} testID={`stat-${label.toLowerCase()}`}>
              <Text style={st.statValue}>{value}</Text>
              <Text style={st.statLabel}>{label}</Text>
            </View>
          ))}
        </View>
      </View>
      <ZScroll contentContainerStyle={z.screenPad} refreshControl={refreshControl}>
        <CorrectionsCard />
        {empty ? (
          <EmptyState
            icon="clipboard"
            headline="No assessments yet"
            lines={["You'll see your allocated cases here 2 days before the site-assessment date."]}
            testID="dashboard-empty"
          />
        ) : null}
        {next ? (
          <>
            <DashLabel label="Next assessment" right={<Text style={st.link} onPress={() => onTab('assessments')} testID="see-all">See all</Text>} />
            <NextCard a={next} d={stored[next.zedId]} onView={onView} onClean={onClean} onTeam={setTeam} />
          </>
        ) : null}
        {ongoing.length ? <DashLabel label="Ongoing assessments" /> : null}
        {ongoing.map(a => (
          <OngoingCard key={keyOf(a)} a={a} d={stored[a.zedId]} onView={onView} onClean={onClean} />
        ))}
        {/* 2026-11-20: the incentive scheme applications allotted to the assessor for onsite verification (V4, not in 04). */}
        <SchemeVisitsHomeCard />
        {/* 2026-11-21: the Bronze surveillance cases (desktop assessor, surveillance host). */}
        <BronzeCasesSection />
        {empty ? null : (
          <>
            <DashLabel label="Quick actions" />
            <View style={st.quick}>
              <QuickAction icon="clipboard" label="My assessments" onPress={() => onTab('assessments')} testID="quick-assessments" />
              <QuickAction icon="document" label="Reports" onPress={() => onTab('reports')} testID="quick-reports" />
              <QuickAction icon="bell" label="Alerts" onPress={() => nav.push('Notifications')} testID="quick-notifications" />
              <QuickAction icon="help" label="Help" onPress={() => nav.push('Help')} testID="quick-help" />
            </View>
          </>
        )}
      </ZScroll>
      {team ? <TeamPopup a={team} onClose={() => setTeam(null)} /> : null}
    </View>
  );
}

/**
 * 2026-11-16: answers of the assessor's Basic Information the agency sent back for correction (Admin → App Forms →
 * Validation required on the site assessment form); nothing when none.
 */
function CorrectionsCard() {
  const app = useSa();
  const nav = useNavigation();
  const [count, setCount] = useState(0);
  useEffect(() => {
    let alive = true;
    isNetworkAvailable()
      .then(online => (online ? app.formCorrections() : []))
      .then(list => alive && setCount(list.length))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [app]);
  if (!count) return null;
  return (
    <Card onPress={() => nav.push('Corrections')} testID="corrections-card" style={{ marginBottom: 12, borderColor: C.danger, borderWidth: 1 }}>
      <View style={z.rowBetween}>
        <Text style={z.title}>Corrections from the agency</Text>
        <Badge label={String(count)} tone="danger" small testID="corrections-count" />
      </View>
      <Text style={[z.muted, { marginTop: 4 }]}>
        {count === 1 ? '1 Basic Information answer was sent back. Tap to correct it.' : `${count} Basic Information answers were sent back. Tap to correct them.`}
      </Text>
    </Card>
  );
}

function QuickAction({ icon, label, onPress, testID }: { icon: IconName; label: string; onPress: () => void; testID: string }) {
  return (
    <Pressable style={st.quickItem} onPress={onPress} testID={testID} accessibilityLabel={label}>
      <View style={st.quickWell}>
        <ZIcon name={icon} size={22} color={C.primary} />
      </View>
      <Text style={st.quickLabel}>{label}</Text>
    </Pressable>
  );
}

/** 04's section heading: small grey capitals, the link on the right. */
function DashLabel({ label, right }: { label: string; right?: React.ReactNode }) {
  return (
    <View style={st.dashLabelRow}>
      <Text style={st.dashLabel}>{label.toUpperCase()}</Text>
      {right}
    </View>
  );
}

/** 04's soft status chip: Scheduled blue, In Progress amber, others in their tone. */
function StatusChip({ a, d }: { a: AssessmentSummary; d?: AssessmentDetails }) {
  const stage = stageOf(a, d);
  const t = stage === 'scheduled' ? { bg: C.infoBg, fg: C.infoText } : stage === 'inProgress' ? { bg: C.warningBg, fg: C.warningText } : null;
  if (!t) return <Badge label={statusLabel(a, d)} tone={toneOf(stage)} small testID={`status-${a.zedId}`} />;
  return (
    <View style={[st.softChip, { backgroundColor: t.bg }]}>
      <Text style={[st.softChipText, { color: t.fg }]} testID={`status-${a.zedId}`}>
        {statusLabel(a, d)}
      </Text>
    </View>
  );
}

/** "View ->" and "x Clean data" under a dashboard card (the sheet says when nothing is kept on the phone). */
function CardButtons({ a, d, onView, onClean }: { a: AssessmentSummary; d?: AssessmentDetails; onView: (a: AssessmentSummary) => void; onClean: (a: AssessmentSummary) => void }) {
  return (
    <View style={st.cardActions}>
      {a.canOpen !== false || d ? (
        <ZButton title="View" icon="arrow-right" small onPress={() => onView(a)} style={st.viewButton} testID={`view-${a.zedId}`} />
      ) : (
        <Text style={[z.muted, st.updated]}>{a.statusDate ? `Updated ${formatDate(a.statusDate)}` : ''}</Text>
      )}
      <ZButton title="Clean data" icon="close" variant="dangerOutline" small onPress={() => onClean(a)} style={st.cleanButton} testID={`clean-${a.zedId}`} />
    </View>
  );
}

/** 04 NEXT ASSESSMENT: level and status, the unit, its place, the date range, the team, View / Clean data. */
function NextCard({ a, d, onView, onClean, onTeam }: { a: AssessmentSummary; d?: AssessmentDetails; onView: (a: AssessmentSummary) => void; onClean: (a: AssessmentSummary) => void; onTeam: (a: AssessmentSummary) => void }) {
  const teamSize = a.team?.length ?? 0;
  const range = formatRange(a.assessmentDate, a.assessmentEndDate);
  return (
    <Card style={st.dashCard} testID={`assessment-${a.zedId}`}>
      <View style={z.rowBetween}>
        <LevelBadge certification={a.certificationType} name={a.levelName} small />
        <StatusChip a={a} d={d} />
      </View>
      <Text style={st.nextName}>{nameOf(a)}</Text>
      {placeOf(a) ? <Text style={st.place}>{placeOf(a)}</Text> : null}
      <View style={[z.rowBetween, st.dateRow]}>
        <View style={[z.rowCenter, { flexShrink: 1 }]}>
          <ZIcon name="calendar" size={15} color={C.tSecondary} />
          <Text style={st.metaText} testID={`range-${a.zedId}`}>
            {range}
          </Text>
        </View>
        {teamSize > 0 ? (
          <Pressable style={st.teamChip} onPress={() => onTeam(a)} testID={`team-${a.zedId}`} accessibilityLabel="Assessment team">
            <ZIcon name="users" size={13} color={C.primaryText} />
            <Text style={st.teamText}>{`${teamSize} member team`}</Text>
            <ZIcon name="chevron-right" size={12} color={C.primaryText} />
          </Pressable>
        ) : null}
      </View>
      <CardButtons a={a} d={d} onView={onView} onClean={onClean} />
    </Card>
  );
}

/** 04 ONGOING ASSESSMENTS: the ZED ID, In Progress, the unit with its level, the progress, View / Clean data. */
function OngoingCard({ a, d, onView, onClean }: { a: AssessmentSummary; d?: AssessmentDetails; onView: (a: AssessmentSummary) => void; onClean: (a: AssessmentSummary) => void }) {
  const progress = progressOf(d);
  const pct = Math.round(progress.ratio * 100);
  return (
    <Card style={st.dashCard} testID={`assessment-${a.zedId}`}>
      <View style={z.rowBetween}>
        <Text style={st.mutedId}>{a.zedId}</Text>
        <StatusChip a={a} d={d} />
      </View>
      <View style={[z.rowCenter, st.ongoingNameRow]}>
        <Text style={st.ongoingName}>{nameOf(a)}</Text>
        <LevelBadge certification={a.certificationType} name={a.levelName} small />
      </View>
      <View style={st.progressWrap}>
        <ProgressBar value={progress.ratio} color={C.primary} />
        <Text style={st.progressText} testID={`progress-${a.zedId}`}>{`${pct}% complete`}</Text>
      </View>
      <CardButtons a={a} d={d} onView={onView} onClean={onClean} />
    </Card>
  );
}

function AssessmentCard({
  a,
  d,
  onView,
  onClean,
  onTeam,
  hideId,
}: {
  a: AssessmentSummary;
  d?: AssessmentDetails;
  onView: (a: AssessmentSummary) => void;
  onClean: (a: AssessmentSummary) => void;
  onTeam?: (a: AssessmentSummary) => void;
  hideId?: boolean;
}) {
  const status = statusLabel(a, d);
  const progress = progressOf(d);
  const teamSize = a.team?.length ?? 0;
  const id = a.zedId;
  return (
    <Card style={st.caseCard} testID={`assessment-${id}`}>
      <View style={z.rowBetween}>
        {hideId ? <LevelBadge certification={a.certificationType} name={a.levelName} small /> : <Text style={z.idText}>{id}</Text>}
        <Badge label={status} tone={toneOf(stageOf(a, d))} small testID={`status-${id}`} />
      </View>
      <View style={[z.rowCenter, { marginTop: 6, flexWrap: 'wrap', gap: 8 }]}>
        <Text style={z.h2}>{nameOf(a)}</Text>
        {hideId ? null : <LevelBadge certification={a.certificationType} name={a.levelName} small />}
      </View>
      {placeOf(a) ? (
        <View style={[z.rowCenter, st.meta]}>
          <ZIcon name="map-pin" size={14} color={C.tSecondary} />
          <Text style={st.metaText}>{placeOf(a)}</Text>
        </View>
      ) : null}
      <View style={[z.rowBetween, st.meta]}>
        <View style={z.rowCenter}>
          <ZIcon name="calendar" size={14} color={C.tSecondary} />
          <Text style={st.metaText}>{formatRange(a.assessmentDate, a.assessmentEndDate)}</Text>
        </View>
        {teamSize > 1 && onTeam ? (
          <Pressable style={st.teamChip} onPress={() => onTeam(a)} testID={`team-${id}`}>
            <ZIcon name="users" size={13} color={C.primaryDark} />
            <Text style={st.teamText}>{`${teamSize} member team`}</Text>
            <ZIcon name="chevron-right" size={12} color={C.primaryDark} />
          </Pressable>
        ) : null}
      </View>
      {d && progress.total ? (
        <View style={{ marginTop: 10 }}>
          <ProgressBar value={progress.ratio} />
          <Text style={[z.sub, { marginTop: 6 }]}>{`${Math.round(progress.ratio * 100)}% complete`}</Text>
        </View>
      ) : null}
      <View style={st.cardActions}>
        {a.canOpen !== false || d ? (
          <ZButton title="View" icon="arrow-right" small onPress={() => onView(a)} style={{ minWidth: 110 }} testID={`view-${id}`} />
        ) : (
          <Text style={[z.muted, { alignSelf: 'center' }]}>{a.statusDate ? `Updated ${formatDate(a.statusDate)}` : ''}</Text>
        )}
        {d ? <ZButton title="Clear data" icon="close" variant="dangerOutline" small onPress={() => onClean(a)} style={{ minWidth: 136 }} testID={`clean-${id}`} /> : null}
      </View>
    </Card>
  );
}

// ------------------------------------------------------------------ 04a Team popup

function TeamPopup({ a, onClose }: { a: AssessmentSummary; onClose: () => void }) {
  const team = a.team ?? [];
  return (
    <Modal transparent animationType="fade" onRequestClose={onClose} visible>
      <Sheet onClose={onClose} testID="team-popup">
        <Text style={st.overline}>ASSESSMENT TEAM</Text>
        <Text style={z.h2}>{nameOf(a)}</Text>
        <Text style={[z.sub, { marginBottom: 8 }]}>{`${team.length} member${team.length === 1 ? '' : 's'} assigned by QCI`}</Text>
        <TeamList team={team} />
      </Sheet>
    </Modal>
  );
}

/** The team of an assessment (popup and report cards): name, role, e-mail and phone. */
function TeamList({ team }: { team: TeamMember[] }) {
  return (
    <>
      {team.map((m, i) => (
        <View key={`${m.assessorId ?? i}`} style={[st.member, i > 0 && st.memberDivider]}>
          <Avatar name={m.name ?? m.assessorId ?? '?'} size={44} />
          <View style={{ flex: 1, marginLeft: 12 }}>
            <Text style={z.title}>{m.name ?? m.assessorId}</Text>
            {memberRole(m) ? (
              <View style={{ flexDirection: 'row', marginVertical: 3 }}>
                <Badge label={memberRole(m)} tone="primary" small />
              </View>
            ) : null}
            {m.email ? (
              <Pressable style={z.rowCenter} onPress={() => Linking.openURL('mailto:' + m.email).catch(() => undefined)}>
                <ZIcon name="mail" size={12} color={C.tSecondary} />
                <Text style={st.memberText}>{m.email}</Text>
              </Pressable>
            ) : null}
            {m.mobile ? (
              <Pressable style={z.rowCenter} onPress={() => Linking.openURL('tel:' + m.mobile).catch(() => undefined)}>
                <ZIcon name="phone" size={12} color={C.tSecondary} />
                <Text style={st.memberText}>{m.mobile}</Text>
              </Pressable>
            ) : null}
          </View>
        </View>
      ))}
    </>
  );
}

// ------------------------------------------------------------------ 06 Assessment list

function AssessmentList({ stored, onView, onClean, refreshControl }: ListProps) {
  const app = useSa();
  const [query, setQuery] = useState('');
  const [level, setLevel] = useState('All');
  const list = app.assessments;
  const shown = useMemo(() => list.filter(a => matches(a, query, level)), [list, query, level]);
  // 2026-11-08: ZED-X too, and every level the Admin added that the allotted units have (labelled with its name).
  const filters = useMemo(() => levelFilters(list), [list]);
  return (
    <View style={{ flex: 1 }}>
      <PlainHeader title="My assessments" testID="list-header" />
      <ZScroll contentContainerStyle={z.screenPad} refreshControl={refreshControl} keyboardShouldPersistTaps="handled">
        <Text style={[z.muted, { marginBottom: 10 }]}>{`${list.length} total · ${shown.length} shown`}</Text>
        <View style={st.search}>
          <ZIcon name="search" size={18} color={C.tMuted} />
          <ZedTextInput
            value={query}
            onChangeText={setQuery}
            placeholder="Search by org, ZED ID or level"
            placeholderTextColor={C.tMuted}
            style={st.searchInput}
            autoCapitalize="none"
            testID="list-search"
          />
        </View>
        <View style={st.filters}>
          {filters.map(l => (
            <Chip key={l.code} label={l.label} active={level === l.code} onPress={() => setLevel(l.code)} testID={`filter-${l.code.toLowerCase()}`} />
          ))}
        </View>
        {shown.map(a => (
          <AssessmentCard key={keyOf(a)} a={a} d={stored[a.zedId]} onView={onView} onClean={onClean} />
        ))}
        <BronzeCasesSection testID="bronze-cases-list" />
        {list.length === 0 && app.bronzeCases.length === 0 ? (
          <EmptyState icon="clipboard" headline="No assessments assigned" lines={['When QCI allots an assessment to you, it appears here.']} testID="list-empty" />
        ) : shown.length === 0 ? (
          <EmptyState icon="search" headline="No matching assessments" lines={['Try another name, ZED ID or level.']} testID="list-no-match" />
        ) : null}
      </ZScroll>
    </View>
  );
}

// ------------------------------------------------------------------ 15 Reports

const errorText = (e: unknown) => (typeof e === 'object' && e !== null && 'message' in e ? String((e as { message: unknown }).message) : '');

function Reports({ refreshControl }: { refreshControl: ListProps['refreshControl'] }) {
  const app = useSa();
  const ui = useUi();
  // 2026-12-01: a report the portal refused the sign-in for says so (Admin text); it used to sign the user out.
  const signInAgainText = useAppText('app.assessor.reports.signInAgain');
  const signInAgain = signInAgainText ? htmlToPlain(signInAgainText.html).trim() : '';
  const [query, setQuery] = useState('');
  const all = app.reports;
  const q = query.trim().toLowerCase();
  const list = q ? all.filter(r => [r.enterpriseName, r.zedId, r.baseZedId, r.levelName].some(v => (v ?? '').toLowerCase().includes(q))) : all;

  /**
   * 2026-11-15: the report is a page of the portal (Download PDF there); the portal hands out its address signed for
   * 10 minutes and the browser opens it. Before the server lists the link (an older server), the PDF as before.
   */
  const view = async (r: ReportSummary) => {
    if (!(await isNetworkAvailable())) return ui.toast('Network Unavailable', { long: true });
    if (!r.reportLinkPath) return download(r);
    ui.showLoading();
    try {
      const link = await app.reportLink(r.zedId, r.certificationType, r.reportLinkPath);
      if (String(link.status) === '1' && link.url) await Linking.openURL(link.url);
      else ui.toast(link.errorMessage?.trim() || 'The report is available once the assessment is reviewed.', { long: true });
    } catch (e) {
      if (/\bHTTP 401\b/.test(errorText(e))) ui.showAlert(signInAgain); // 2026-12-01: never a sign-out
      else ui.toast('The report could not be opened right now. Please try again.', { long: true });
    } finally {
      ui.hideLoading();
    }
  };

  const download = async (r: ReportSummary) => {
    const fileName = `SA_Report_${r.zedId}_${r.certificationType}.pdf`;
    ui.showLoading();
    try {
      const local = await zedDevice().downloadFile(app.reportUrl(r.zedId, r.certificationType, r.reportPath), fileName, app.session.appToken);
      zedDevice().openPdf(local, fileName);
    } catch (e) {
      if (/\bHTTP 401\b/.test(errorText(e))) ui.showAlert(signInAgain); // 2026-12-01: never a sign-out
      else ui.toast('Unknown error occurred while downloading file', { long: true });
    } finally {
      ui.hideLoading();
    }
  };

  return (
    <View style={{ flex: 1 }}>
      <PlainHeader title="Reports" testID="reports-header" />
      <ZScroll contentContainerStyle={z.screenPad} refreshControl={refreshControl} keyboardShouldPersistTaps="handled">
        <Text style={[z.muted, { marginBottom: 10 }]}>Submitted and approved assessment reports</Text>
        <View style={[st.search, { marginBottom: 14 }]}>
          <ZIcon name="search" size={18} color={C.tMuted} />
          <ZedTextInput
            value={query}
            onChangeText={setQuery}
            placeholder="Search by org or ZED ID"
            placeholderTextColor={C.tMuted}
            style={st.searchInput}
            autoCapitalize="none"
            testID="reports-search"
          />
        </View>
        {list.map(r => (
          <Card key={keyOf(r)} testID={`report-${r.zedId}`}>
            <View style={z.rowBetween}>
              <Text style={z.idText}>{r.baseZedId || r.zedId}</Text>
              <Badge label={labelOf(r)} tone={toneOf(r.stage)} small />
            </View>
            <Text style={[z.h2, { marginTop: 6 }]}>{r.enterpriseName || r.baseZedId || r.zedId}</Text>
            <View style={{ flexDirection: 'row', marginTop: 4 }}>
              <LevelBadge certification={r.certificationType} name={r.levelName} small />
            </View>
            {r.assessmentDate ? (
              <View style={[z.rowCenter, st.meta]}>
                <ZIcon name="calendar" size={14} color={C.tSecondary} />
                <Text style={st.metaText}>{`Assessment conducted ${formatDate(r.assessmentDate)}`}</Text>
              </View>
            ) : null}
            {r.team?.length ? (
              <View style={[st.memberDivider, { marginTop: 12, paddingTop: 10 }]}>
                <Text style={st.overline}>ASSESSMENT TEAM</Text>
                <TeamList team={r.team} />
              </View>
            ) : null}
            {r.reportAvailable ? (
              <ZButton title="View report" icon="document" variant="outline" small onPress={() => view(r)} style={{ marginTop: 12 }} testID={`report-open-${r.zedId}`} />
            ) : (
              <Text style={[z.muted, { marginTop: 10 }]}>The report is available once the assessment is reviewed.</Text>
            )}
          </Card>
        ))}
        {all.length === 0 ? (
          <EmptyState icon="document" headline="No reports yet" lines={['Reports of the assessments you submit appear here.']} testID="reports-empty" />
        ) : null}
      </ZScroll>
    </View>
  );
}

// ------------------------------------------------------------------ 17 Profile

function ProfileHome() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const me = app.assessor;
  const lead = app.assessments.some(a => a.userType === 1);
  const levels = me?.levels ?? [];

  const signOut = () =>
    ui.alert(null, 'Do you want to sign out?', [
      { text: 'Cancel', style: 'cancel' },
      {
        text: 'Sign out',
        style: 'destructive',
        onPress: () => {
          app.signOut();
          nav.reset([{ name: 'Login' }]);
        },
      },
    ]);

  return (
    <ZScroll contentContainerStyle={{ paddingBottom: 32 }} testID="profile">
      <HeroHeader title="" right={<View />}>
        <View style={{ alignItems: 'center' }}>
          <Avatar name={me?.name || me?.assessorId || '?'} size={72} color={C.heroOverlay} />
          <Text style={st.profileName}>{me?.name || me?.assessorId}</Text>
          <Text style={st.heroMeta}>{roleOf(lead ? 1 : 2)}</Text>
          <View style={st.idPill}>
            <Text style={st.idPillText}>{me?.assessorId}</Text>
          </View>
        </View>
      </HeroHeader>
      <View style={z.screenPad}>
        <SectionLabel label="Account" />
        <Card style={{ paddingVertical: 4 }}>
          <ListRow icon="user" title="View profile" onPress={() => nav.push('ViewProfile')} testID="profile-view" />
          <ListRow icon="help" title="Help & support" onPress={() => nav.push('Help')} testID="profile-help" />
          <ListRow icon="shield" title="About ZED" onPress={() => nav.push('About')} last testID="profile-about" />
        </Card>
        <SectionLabel label="Certification levels you're qualified for" />
        <Card style={{ paddingVertical: 4 }}>
          {levels.length ? (
            levels.map((l, i) => (
              <View key={`${l.code ?? i}`} style={[st.levelRow, i < levels.length - 1 && st.memberDivider]}>
                <View style={st.levelWell}>
                  <ZIcon name="shield" size={14} color={C.primary} />
                </View>
                <Text style={z.body}>{`ZED ${l.name || l.code} Certification`}</Text>
              </View>
            ))
          ) : (
            <Text style={[z.sub, { paddingVertical: 12 }]}>No qualification levels yet</Text>
          )}
        </Card>
        <ZButton title="Sign out" icon="logout" variant="dangerOutline" onPress={signOut} style={{ marginTop: 8 }} testID="sign-out" />
      </View>
    </ZScroll>
  );
}

const st = StyleSheet.create({
  dashHero: { backgroundColor: C.primary, paddingHorizontal: 20, paddingBottom: 18, overflow: 'hidden' },
  welcome: { color: C.heroSubText, fontSize: 13 },
  dashName: { color: C.tInverse, fontSize: 22, fontWeight: '700', marginTop: 2 },
  bell: { width: 40, height: 40, borderRadius: 12, backgroundColor: C.heroOverlay, alignItems: 'center', justifyContent: 'center' },
  bellDot: { position: 'absolute', top: -4, right: -4, minWidth: 16, height: 16, borderRadius: 8, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 3 },
  bellDotText: { color: C.tInverse, fontSize: 11, fontWeight: '700' },
  heroMeta: { color: C.heroSubText, fontSize: 13, marginTop: 2 },
  stats: { flexDirection: 'row', backgroundColor: C.heroOverlay, borderRadius: 14, paddingVertical: 14, marginTop: 16 },
  stat: { flex: 1, alignItems: 'center' },
  statValue: { color: C.tInverse, fontSize: 22, fontWeight: '700' },
  statLabel: { color: C.heroSubText, fontSize: 11, fontWeight: '700', letterSpacing: 0.6, marginTop: 4 },
  link: { color: C.primaryText, fontWeight: '700', fontSize: 13 },
  meta: { marginTop: 8 },
  metaText: { fontSize: 13, color: C.tSecondary, marginLeft: 6 },
  teamChip: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.primaryBg, borderRadius: 11, paddingHorizontal: 10, paddingVertical: 4, gap: 5 },
  teamText: { color: C.primaryText, fontSize: 11, fontWeight: '700' },
  cardActions: { flexDirection: 'row', justifyContent: 'space-between', borderTopColor: C.divider, borderTopWidth: 1, marginTop: 12, paddingTop: 12 },
  quick: { flexDirection: 'row', justifyContent: 'space-around' },
  quickItem: { alignItems: 'center', width: 76 },
  quickWell: { width: 48, height: 48, borderRadius: 14, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  quickLabel: { fontSize: 11, fontWeight: '600', color: C.tSecondary, marginTop: 6, textAlign: 'center' },
  dashLabelRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 16, marginBottom: 10, paddingHorizontal: 8 },
  dashLabel: { fontSize: 12, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.5 },
  dashCard: { borderRadius: 16 },
  softChip: { borderRadius: 11, paddingHorizontal: 10, paddingVertical: 3 },
  softChipText: { fontSize: 11, fontWeight: '800', letterSpacing: 0.4 },
  nextName: { fontSize: 18, fontWeight: '800', color: C.tPrimary, marginTop: 10 },
  place: { fontSize: 12, fontWeight: '500', color: C.tMuted, marginTop: 4 },
  dateRow: { marginTop: 14, gap: 8, flexWrap: 'wrap' },
  mutedId: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.5 },
  ongoingNameRow: { marginTop: 8, flexWrap: 'wrap', gap: 10 },
  ongoingName: { fontSize: 16, fontWeight: '700', color: C.tPrimary, flexShrink: 1 },
  progressWrap: { marginTop: 16 },
  progressText: { fontSize: 12, fontWeight: '500', color: C.tSecondary, marginTop: 8 },
  viewButton: { minWidth: 110 },
  cleanButton: { minWidth: 134 },
  updated: { alignSelf: 'center' },
  overline: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.8 },
  member: { flexDirection: 'row', paddingVertical: 10 },
  memberDivider: { borderTopColor: C.divider, borderTopWidth: 1 },
  memberText: { fontSize: 12, color: C.tSecondary, marginLeft: 6 },
  search: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.surface, borderColor: C.primaryEdge, borderWidth: 1, borderRadius: 10, paddingHorizontal: 12, minHeight: 44 },
  caseCard: { borderLeftWidth: 4, borderLeftColor: C.primary },
  searchInput: { flex: 1, marginLeft: 8, fontSize: 14, color: C.tPrimary },
  filters: { flexDirection: 'row', gap: 8, marginVertical: 14 },
  profileName: { color: C.tInverse, fontSize: 20, fontWeight: '700', marginTop: 10 },
  idPill: { backgroundColor: C.heroOverlay, borderRadius: 10, paddingHorizontal: 40, paddingVertical: 3, marginTop: 10 },
  idPillText: { color: C.tInverse, fontSize: 11, fontWeight: '700', letterSpacing: 1 },
  levelRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  levelWell: { width: 26, height: 26, borderRadius: 8, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
});
