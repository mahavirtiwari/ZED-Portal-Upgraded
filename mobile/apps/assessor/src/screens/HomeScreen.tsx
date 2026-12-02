import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { Linking, Modal, Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, useBackHandler, useNavigation, useRoute, useUi, zedDevice, ZedTextInput } from '@zed/shared';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { useSa } from '../app/context';
import type { SaApp } from '../app/SaApp';
import { useT, type T } from '../content/texts';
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
import { Avatar, Badge, BottomTabs, C, Card, Chip, EmptyState, GradientFill, HeroHeader, LevelBadge, ListRow, Page, PlainHeader, ProgressBar, SectionLabel, Sheet, z, ZButton, ZIcon, ZScroll, type TabKey } from '../ui/zed';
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

const statusLabel = (a: AssessmentSummary, d: AssessmentDetails | undefined, t: T) => {
  const stage = stageOf(a, d);
  return stage === (a.stage ?? 'scheduled') ? labelOf(a, t) : labelOf({ stage }, t);
};

/** New (redesign): Home, Assessments, Reports and Profile behind the bottom tabs. */
export function HomeScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ tab?: TabKey; saDateDue?: boolean }>();
  const t = useT();
  const windowNote = t('login.windowNote');
  const [tab, setTab] = useState<TabKey>(params.tab ?? 'home');
  const [refreshing, setRefreshing] = useState(false);
  const [cleaned, setCleaned] = useState(0);
  /** 2026-11-18: the assessment whose Clear data sheet is open (section by section). */
  const [clearing, setClearing] = useState<AssessmentSummary | null>(null);
  const stored = useStored(app, app.assessments, cleaned);

  useBackHandler(() => {
    if (tab !== 'home') setTab('home');
    else showExitAlert(ui, t);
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
    if (params.saDateDue && windowNote) ui.alert(null, windowNote, [{ text: t('common.ok') }], false);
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
  const t = useT();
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
            <Text style={st.welcome}>{t('dashboard.welcome')}</Text>
            <Text style={st.dashName} numberOfLines={1} testID="header-title">
              {me?.name || me?.assessorId || ''}
            </Text>
            <Text style={st.heroMeta}>{[lead ? t('dashboard.roleLead') : list.length ? t('dashboard.roleAssessor') : '', me?.assessorId].filter(Boolean).join(' · ')}</Text>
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
              ['total', t('dashboard.stat.total'), n.total],
              ['upcoming', t('dashboard.stat.upcoming'), n.upcoming],
              ['ongoing', t('dashboard.stat.ongoing'), n.ongoing],
              ['submitted', t('dashboard.stat.submitted'), n.submitted],
            ] as const
          ).map(([id, label, value]) => (
            <View key={id} style={st.stat} testID={`stat-${id}`}>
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
            headline={t('dashboard.emptyHeadline')}
            lines={[t('dashboard.emptyText')]}
            testID="dashboard-empty"
          />
        ) : null}
        {next ? (
          <>
            <DashLabel label={t('dashboard.next')} right={<Text style={st.link} onPress={() => onTab('assessments')} testID="see-all">{t('dashboard.seeAll')}</Text>} />
            <NextCard a={next} d={stored[next.zedId]} onView={onView} onClean={onClean} onTeam={setTeam} />
          </>
        ) : null}
        {ongoing.length ? <DashLabel label={t('dashboard.ongoing')} /> : null}
        {ongoing.map(a => (
          <OngoingCard key={keyOf(a)} a={a} d={stored[a.zedId]} onView={onView} onClean={onClean} />
        ))}
        {/* 2026-11-20: the incentive scheme applications allotted to the assessor for onsite verification (V4, not in 04);
            2026-12-02: shown only when at least one is allotted (the user removed the empty card). Quick actions removed too. */}
        <SchemeVisitsHomeCard />
        {/* 2026-11-21: the Bronze surveillance cases (desktop assessor, surveillance host). */}
        <BronzeCasesSection />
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
  const t = useT();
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
        <Text style={z.title}>{t('dashboard.corrections.title')}</Text>
        <Badge label={String(count)} tone="danger" small testID="corrections-count" />
      </View>
      <Text style={[z.muted, { marginTop: 4 }]}>
        {count === 1 ? t('dashboard.corrections.one') : t('dashboard.corrections.other', { Count: count })}
      </Text>
    </Card>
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
  const t = useT();
  const soft = stage === 'scheduled' ? { bg: C.infoBg, fg: C.infoText } : stage === 'inProgress' ? { bg: C.warningBg, fg: C.warningText } : null;
  if (!soft) return <Badge label={statusLabel(a, d, t)} tone={toneOf(stage)} small testID={`status-${a.zedId}`} />;
  return (
    <View style={[st.softChip, { backgroundColor: soft.bg }]}>
      <Text style={[st.softChipText, { color: soft.fg }]} testID={`status-${a.zedId}`}>
        {statusLabel(a, d, t)}
      </Text>
    </View>
  );
}

/** "View ->" and "x Clean data" under a dashboard card (the sheet says when nothing is kept on the phone). */
function CardButtons({ a, d, onView, onClean }: { a: AssessmentSummary; d?: AssessmentDetails; onView: (a: AssessmentSummary) => void; onClean: (a: AssessmentSummary) => void }) {
  const t = useT();
  return (
    <View style={st.cardActions}>
      {a.canOpen !== false || d ? (
        <ZButton title={t('card.view')} icon="arrow-right" small onPress={() => onView(a)} style={st.viewButton} testID={`view-${a.zedId}`} />
      ) : (
        <Text style={[z.muted, st.updated]}>{a.statusDate ? t('card.updated', { Date: formatDate(a.statusDate) }) : ''}</Text>
      )}
      <ZButton title={t('card.cleanData')} icon="close" variant="dangerOutline" small onPress={() => onClean(a)} style={st.cleanButton} testID={`clean-${a.zedId}`} />
    </View>
  );
}

/** 04 NEXT ASSESSMENT: level and status, the unit, its place, the date range, the team, View / Clean data. */
function NextCard({ a, d, onView, onClean, onTeam }: { a: AssessmentSummary; d?: AssessmentDetails; onView: (a: AssessmentSummary) => void; onClean: (a: AssessmentSummary) => void; onTeam: (a: AssessmentSummary) => void }) {
  const t = useT();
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
            <Text style={st.teamText}>{t('card.teamSize', { Count: teamSize })}</Text>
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
  const t = useT();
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
        <Text style={st.progressText} testID={`progress-${a.zedId}`}>{t('card.complete', { Percent: pct })}</Text>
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
  const t = useT();
  const status = statusLabel(a, d, t);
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
            <Text style={st.teamText}>{t('card.teamSize', { Count: teamSize })}</Text>
            <ZIcon name="chevron-right" size={12} color={C.primaryDark} />
          </Pressable>
        ) : null}
      </View>
      {d && progress.total ? (
        <View style={{ marginTop: 10 }}>
          <ProgressBar value={progress.ratio} />
          <Text style={[z.sub, { marginTop: 6 }]}>{t('card.complete', { Percent: Math.round(progress.ratio * 100) })}</Text>
        </View>
      ) : null}
      <View style={st.cardActions}>
        {a.canOpen !== false || d ? (
          <ZButton title={t('card.view')} icon="arrow-right" small onPress={() => onView(a)} style={{ minWidth: 110 }} testID={`view-${id}`} />
        ) : (
          <Text style={[z.muted, { alignSelf: 'center' }]}>{a.statusDate ? t('card.updated', { Date: formatDate(a.statusDate) }) : ''}</Text>
        )}
        {d ? <ZButton title={t('card.clearData')} icon="close" variant="dangerOutline" small onPress={() => onClean(a)} style={{ minWidth: 136 }} testID={`clean-${id}`} /> : null}
      </View>
    </Card>
  );
}

// ------------------------------------------------------------------ 04a Team popup

function TeamPopup({ a, onClose }: { a: AssessmentSummary; onClose: () => void }) {
  const t = useT();
  const team = a.team ?? [];
  return (
    <Modal transparent animationType="fade" onRequestClose={onClose} visible>
      <Sheet onClose={onClose} testID="team-popup">
        <Text style={st.overline}>{t('team.heading')}</Text>
        <Text style={z.h2}>{nameOf(a)}</Text>
        <Text style={[z.sub, { marginBottom: 8 }]}>{t(team.length === 1 ? 'team.assigned.one' : 'team.assigned.other', { Count: team.length })}</Text>
        <TeamList team={team} />
      </Sheet>
    </Modal>
  );
}

/** The team of an assessment (popup and report cards): name, role, e-mail and phone. */
function TeamList({ team }: { team: TeamMember[] }) {
  const t = useT();
  return (
    <>
      {team.map((m, i) => (
        <View key={`${m.assessorId ?? i}`} style={[st.member, i > 0 && st.memberDivider]}>
          <Avatar name={m.name ?? m.assessorId ?? '?'} size={44} />
          <View style={{ flex: 1, marginLeft: 12 }}>
            <Text style={z.title}>{m.name ?? m.assessorId}</Text>
            {memberRole(m, t) ? (
              <View style={{ flexDirection: 'row', marginVertical: 3 }}>
                <Badge label={memberRole(m, t)} tone="primary" small />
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
  const t = useT();
  const [query, setQuery] = useState('');
  const [level, setLevel] = useState('All');
  const list = app.assessments;
  const shown = useMemo(() => list.filter(a => matches(a, query, level)), [list, query, level]);
  // 2026-11-08: ZED-X too, and every level the Admin added that the allotted units have (labelled with its name).
  const filters = useMemo(() => levelFilters(list, t), [list, t]);
  return (
    <View style={{ flex: 1 }}>
      <PlainHeader title={t('cases.title')} testID="list-header" />
      <ZScroll contentContainerStyle={z.screenPad} refreshControl={refreshControl} keyboardShouldPersistTaps="handled">
        <Text style={[z.muted, { marginBottom: 10 }]}>{t('cases.count', { Total: list.length, Shown: shown.length })}</Text>
        <View style={st.search}>
          <ZIcon name="search" size={18} color={C.tMuted} />
          <ZedTextInput
            value={query}
            onChangeText={setQuery}
            placeholder={t('cases.search')}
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
          <EmptyState icon="clipboard" headline={t('cases.emptyHeadline')} lines={[t('cases.emptyText')]} testID="list-empty" />
        ) : shown.length === 0 ? (
          <EmptyState icon="search" headline={t('cases.noMatchHeadline')} lines={[t('cases.noMatchText')]} testID="list-no-match" />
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
  const t = useT();
  // 2026-12-01: a report the portal refused the sign-in for says so (Admin text); it used to sign the user out.
  const signInAgain = t('reports.signInAgain');
  const [query, setQuery] = useState('');
  const all = app.reports;
  const q = query.trim().toLowerCase();
  const list = q ? all.filter(r => [r.enterpriseName, r.zedId, r.baseZedId, r.levelName].some(v => (v ?? '').toLowerCase().includes(q))) : all;

  /**
   * 2026-11-15: the report is a page of the portal (Download PDF there); the portal hands out its address signed for
   * 10 minutes and the browser opens it. Before the server lists the link (an older server), the PDF as before.
   */
  const view = async (r: ReportSummary) => {
    if (!(await isNetworkAvailable())) return ui.toast(t('reports.networkUnavailable'), { long: true });
    if (!r.reportLinkPath) return download(r);
    ui.showLoading();
    try {
      const link = await app.reportLink(r.zedId, r.certificationType, r.reportLinkPath);
      if (String(link.status) === '1' && link.url) await Linking.openURL(link.url);
      else ui.toast(link.errorMessage?.trim() || t('reports.notReviewed'), { long: true });
    } catch (e) {
      if (/\bHTTP 401\b/.test(errorText(e))) ui.showAlert(signInAgain); // 2026-12-01: never a sign-out
      else ui.toast(t('reports.openFailed'), { long: true });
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
      else ui.toast(t('reports.downloadFailed'), { long: true });
    } finally {
      ui.hideLoading();
    }
  };

  return (
    <View style={{ flex: 1 }}>
      <PlainHeader title={t('reports.title')} testID="reports-header" />
      <ZScroll contentContainerStyle={z.screenPad} refreshControl={refreshControl} keyboardShouldPersistTaps="handled">
        <Text style={[z.muted, { marginBottom: 10 }]}>{t('reports.subtitle')}</Text>
        <View style={[st.search, { marginBottom: 14 }]}>
          <ZIcon name="search" size={18} color={C.tMuted} />
          <ZedTextInput
            value={query}
            onChangeText={setQuery}
            placeholder={t('reports.search')}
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
              <Badge label={labelOf(r, t)} tone={toneOf(r.stage)} small />
            </View>
            <Text style={[z.h2, { marginTop: 6 }]}>{r.enterpriseName || r.baseZedId || r.zedId}</Text>
            <View style={{ flexDirection: 'row', marginTop: 4 }}>
              <LevelBadge certification={r.certificationType} name={r.levelName} small />
            </View>
            {r.assessmentDate ? (
              <View style={[z.rowCenter, st.meta]}>
                <ZIcon name="calendar" size={14} color={C.tSecondary} />
                <Text style={st.metaText}>{t('reports.conducted', { Date: formatDate(r.assessmentDate) })}</Text>
              </View>
            ) : null}
            {r.team?.length ? (
              <View style={[st.memberDivider, { marginTop: 12, paddingTop: 10 }]}>
                <Text style={st.overline}>{t('reports.teamHeading')}</Text>
                <TeamList team={r.team} />
              </View>
            ) : null}
            {r.reportAvailable ? (
              <ZButton title={t('reports.view')} icon="document" variant="outline" small onPress={() => view(r)} style={{ marginTop: 12 }} testID={`report-open-${r.zedId}`} />
            ) : (
              <Text style={[z.muted, { marginTop: 10 }]}>{t('reports.notReviewed')}</Text>
            )}
          </Card>
        ))}
        {all.length === 0 ? (
          <EmptyState icon="document" headline={t('reports.emptyHeadline')} lines={[t('reports.emptyText')]} testID="reports-empty" />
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
  const t = useT();
  const me = app.assessor;
  const lead = app.assessments.some(a => a.userType === 1);
  const levels = me?.levels ?? [];

  const signOut = () =>
    ui.alert(null, t('menu.signOutConfirm'), [
      { text: t('common.cancel'), style: 'cancel' },
      {
        text: t('menu.signOut'),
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
          <Text style={st.heroMeta}>{roleOf(lead ? 1 : 2, t)}</Text>
          <View style={st.idPill}>
            <Text style={st.idPillText}>{me?.assessorId}</Text>
          </View>
        </View>
      </HeroHeader>
      <View style={z.screenPad}>
        <SectionLabel label={t('menu.account')} />
        <Card style={{ paddingVertical: 4 }}>
          <ListRow icon="user" title={t('menu.viewProfile')} onPress={() => nav.push('ViewProfile')} testID="profile-view" />
          <ListRow icon="help" title={t('menu.help')} onPress={() => nav.push('Help')} testID="profile-help" />
          <ListRow icon="shield" title={t('menu.about')} onPress={() => nav.push('About')} last testID="profile-about" />
        </Card>
        <SectionLabel label={t('menu.levels')} />
        <Card style={{ paddingVertical: 4 }}>
          {levels.length ? (
            levels.map((l, i) => (
              <View key={`${l.code ?? i}`} style={[st.levelRow, i < levels.length - 1 && st.memberDivider]}>
                <View style={st.levelWell}>
                  <ZIcon name="shield" size={14} color={C.primary} />
                </View>
                <Text style={z.body}>{t('menu.levelRow', { Level: l.name || l.code })}</Text>
              </View>
            ))
          ) : (
            <Text style={[z.sub, { paddingVertical: 12 }]}>{t('menu.noLevels')}</Text>
          )}
        </Card>
        <ZButton title={t('menu.signOut')} icon="logout" variant="dangerOutline" onPress={signOut} style={{ marginTop: 8 }} testID="sign-out" />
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
  /** 2026-12-02: no orange side line (the user removed it). */
  caseCard: {},
  searchInput: { flex: 1, marginLeft: 8, fontSize: 14, color: C.tPrimary },
  /** Level chips wrap onto a second line (Admin-added levels too) instead of running off the screen; the chips keep their own right margin. */
  filters: { flexDirection: 'row', flexWrap: 'wrap', rowGap: 8, marginVertical: 14 },
  profileName: { color: C.tInverse, fontSize: 20, fontWeight: '700', marginTop: 10 },
  idPill: { backgroundColor: C.heroOverlay, borderRadius: 10, paddingHorizontal: 40, paddingVertical: 3, marginTop: 10 },
  idPillText: { color: C.tInverse, fontSize: 11, fontWeight: '700', letterSpacing: 1 },
  levelRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 10 },
  levelWell: { width: 26, height: 26, borderRadius: 8, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center', marginRight: 12 },
});
