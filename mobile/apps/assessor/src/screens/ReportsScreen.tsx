import React, { useEffect, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, RefreshControl, SectionList, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, useBrandTheme, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { formatDate, keyOf, labelOf, placeOf, roleOf, toneOf, type ReportSummary } from '../portfolio';
import { dayMonth, groupByMonth, hasMoreReports, monthTitle, REPORT_PERIODS, reportDate, type LevelCount, type ReportSection } from '../reports';
import { Badge, C, Chip, EmptyState, LevelBadge, PlainHeader, Strip, z, ZButton, ZIcon } from '../ui/zed';
import { TeamList, teamStyles } from './TeamList';

/** Wait this long after the last key before the search is sent. */
export const SEARCH_DEBOUNCE_MS = 400;

/**
 * 15 Reports, 2026-12-03 (100+ assessments): the assessments the assessor submitted, a page at a time (SaApp.reportsView).
 * Summary tiles per level (the server's counts), a search across all of them, level and period filters, months as sections,
 * one compact row per assessment that opens in place (status, location, team). Assessors see no report itself (2026-12-03).
 */
export function ReportsScreen({ refreshControl }: { refreshControl: React.ReactElement<React.ComponentProps<typeof RefreshControl>> }) {
  const app = useSa();
  const t = useT();
  const v = app.reportsView;
  const [text, setText] = useState(v.query.search);
  const [open, setOpen] = useState<string | null>(null);

  // The search goes to the server once typing stops.
  useEffect(() => {
    if (text.trim() === app.reportsView.query.search.trim()) return;
    const h = setTimeout(() => app.loadReports({ search: text }), SEARCH_DEBOUNCE_MS);
    return () => clearTimeout(h);
  }, [app, text]);

  // Opened without a network: the kept list, marked offline (Home's refresh does not run then).
  useEffect(() => {
    let alive = true;
    isNetworkAvailable()
      .then(on => {
        if (alive && !on) app.loadReports();
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [app]);

  const sections = useMemo(() => groupByMonth(v.items, v.monthCounts), [v.items, v.monthCounts]);
  const allCount = v.levelCounts.reduce((n, l) => n + l.count, 0);
  const setLevel = (level: string) => {
    setOpen(null);
    app.loadReports({ level });
  };
  const more = hasMoreReports(v) && !v.offline;
  const left = Math.min(v.pageSize, v.total - v.items.length);

  const header = (
    <View>
      <View style={st.tiles}>
        <Tile label={t('reports.tileAll')} count={allCount} active={v.query.level === 'All'} onPress={() => setLevel('All')} testID="reports-tile-all" />
        {v.levelCounts.map(l => (
          <Tile key={l.code} label={levelLabel(l)} count={l.count} active={same(v.query.level, l.code)} onPress={() => setLevel(l.code)} testID={`reports-tile-${l.code.toLowerCase()}`} />
        ))}
      </View>
      <View style={st.search}>
        <ZIcon name="search" size={18} color={C.tMuted} />
        <ZedTextInput
          value={text}
          onChangeText={setText}
          placeholder={t('reports.search')}
          placeholderTextColor={C.tMuted}
          style={st.searchInput}
          autoCapitalize="none"
          returnKeyType="search"
          onSubmitEditing={() => app.loadReports({ search: text })}
          testID="reports-search"
        />
      </View>
      <View style={st.filters}>
        <Chip label={t('reports.levelAll')} active={v.query.level === 'All'} onPress={() => setLevel('All')} testID="reports-level-all" />
        {v.levelCounts.map(l => (
          <Chip key={l.code} label={levelLabel(l)} active={same(v.query.level, l.code)} onPress={() => setLevel(l.code)} testID={`reports-level-${l.code.toLowerCase()}`} />
        ))}
      </View>
      <View style={[st.filters, { marginTop: 0 }]}>
        {REPORT_PERIODS.map(p => (
          <Chip
            key={p}
            label={t(`reports.period.${p}`)}
            active={v.query.period === p}
            onPress={() => {
              setOpen(null);
              app.loadReports({ period: p });
            }}
            testID={`reports-period-${p}`}
          />
        ))}
      </View>
      {v.offline ? <Strip text={t('reports.offline')} tone="warning" icon="info" /> : null}
      {v.failed ? <Strip text={t('reports.loadFailed')} tone="danger" icon="info" /> : null}
      {v.items.length > 0 ? (
        <View style={[z.rowCenter, st.listHead]}>
          <ZIcon name="calendar" size={14} color={C.tMuted} />
          <Text style={[z.muted, { marginLeft: 6 }]}>{t('reports.newestFirst')}</Text>
        </View>
      ) : null}
    </View>
  );

  const footer = (
    <View style={st.footer}>
      {v.items.length > 0 ? (
        <Text style={[z.muted, st.center]} testID="reports-showing">
          {t('reports.showing', { Shown: v.items.length, Total: v.total })}
        </Text>
      ) : null}
      {v.loading ? (
        <View style={[z.rowCenter, st.loading]} testID="reports-loading">
          <ActivityIndicator color={C.primary} />
          <Text style={[z.muted, { marginLeft: 8 }]}>{t('reports.loading')}</Text>
        </View>
      ) : more && left > 0 ? (
        <ZButton title={t('reports.loadMore', { Count: left })} variant="outline" small onPress={() => app.loadMoreReports()} style={st.moreButton} testID="reports-load-more" />
      ) : null}
    </View>
  );

  const empty = v.loading ? undefined : v.allTotal === 0 && v.query.search.trim() === '' && v.query.period === 'all' && v.query.level === 'All' ? (
    <EmptyState icon="document" headline={t('reports.emptyHeadline')} lines={[t('reports.emptyText')]} testID="reports-empty" />
  ) : (
    <EmptyState icon="search" headline={t('reports.noMatchHeadline')} lines={[t('reports.noMatchText')]} testID="reports-no-match" />
  );

  return (
    <View style={{ flex: 1 }}>
      <PlainHeader
        title={t('reports.title')}
        subtitle={v.allTotal > 0 ? t(v.allTotal === 1 ? 'reports.count.one' : 'reports.count.other', { Count: v.allTotal }) : t('reports.subtitle')}
        testID="reports-header"
      />
      <SectionList<ReportSummary, ReportSection>
        sections={sections}
        keyExtractor={keyOf}
        renderItem={({ item }) => <ReportRow r={item} open={open === keyOf(item)} onToggle={() => setOpen(o => (o === keyOf(item) ? null : keyOf(item)))} />}
        renderSectionHeader={({ section }) => <MonthHeader section={section} />}
        ListHeaderComponent={header}
        ListFooterComponent={footer}
        ListEmptyComponent={empty}
        onEndReached={() => {
          if (more) app.loadMoreReports();
        }}
        onEndReachedThreshold={0.5}
        initialNumToRender={20}
        stickySectionHeadersEnabled={false}
        refreshControl={refreshControl}
        keyboardShouldPersistTaps="handled"
        contentContainerStyle={z.screenPad}
        testID="reports-list"
      />
    </View>
  );
}

const same = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

/** The level's name (ZED-X, an Admin level's name), else its code. */
const levelLabel = (l: LevelCount) => l.name?.trim() || (l.code === 'ZEDX' ? 'ZED-X' : l.code);

function Tile({ label, count, active, onPress, testID }: { label: string; count: number; active: boolean; onPress: () => void; testID: string }) {
  const on = useBrandTheme()?.mid ?? C.primary;
  return (
    <Pressable style={[st.tile, active && { backgroundColor: on, borderColor: on }]} onPress={onPress} testID={testID} accessibilityRole="button" accessibilityState={{ selected: active }}>
      <Text style={[st.tileCount, active && { color: C.tInverse }]}>{count}</Text>
      <Text style={[st.tileLabel, active && { color: C.tInverse }]}>{label}</Text>
    </Pressable>
  );
}

function MonthHeader({ section }: { section: ReportSection }) {
  const t = useT();
  return (
    <View style={st.month} testID={`reports-month-${section.key || 'none'}`}>
      <Text style={st.monthTitle}>{monthTitle(section.key) ?? t('reports.noDate')}</Text>
      <View style={st.monthCount}>
        <Text style={st.monthCountText}>{section.count}</Text>
      </View>
    </View>
  );
}

/** One assessment: name, level, "ZED ID · date · role"; tapped, its status, location and team below. */
function ReportRow({ r, open, onToggle }: { r: ReportSummary; open: boolean; onToggle: () => void }) {
  const t = useT();
  const id = r.baseZedId || r.zedId;
  const place = placeOf(r);
  const role = r.role === 'Lead' ? roleOf(1, t) : r.role === 'Co' ? roleOf(2, t) : '';
  const meta = t('reports.rowMeta', { ZedId: id, Date: dayMonth(reportDate(r)), Role: role })
    .split(' · ')
    .filter(p => p.trim())
    .join(' · ');
  return (
    <View style={[st.row, open && st.rowOpen]} testID={`report-${r.zedId}`}>
      <Pressable onPress={onToggle} accessibilityRole="button" accessibilityState={{ expanded: open }} testID={`report-toggle-${r.zedId}`}>
        <View style={st.rowTop}>
          <Text style={st.rowName}>{r.enterpriseName || id}</Text>
          <LevelBadge certification={r.certificationType} name={r.levelName} small />
          <View style={{ marginLeft: 6 }}>
            <ZIcon name={open ? 'chevron-down' : 'chevron-right'} size={16} color={C.tMuted} />
          </View>
        </View>
        <Text style={st.rowMeta}>{meta}</Text>
      </Pressable>
      {open ? (
        <View style={st.details} testID={`report-details-${r.zedId}`}>
          <Text style={st.overline}>{t('reports.statusHeading')}</Text>
          <View style={[z.rowCenter, st.detailLine]}>
            <Badge label={labelOf(r, t)} tone={toneOf(r.stage)} small />
            {r.statusDate ? <Text style={[st.detailText, { marginLeft: 8 }]}>{t('reports.updated', { Date: formatDate(r.statusDate) })}</Text> : null}
          </View>
          {r.assessmentDate ? (
            <View style={[z.rowCenter, st.detailLine]}>
              <ZIcon name="calendar" size={14} color={C.tSecondary} />
              <Text style={[st.detailText, { marginLeft: 6 }]}>{t('reports.conducted', { Date: formatDate(r.assessmentDate) })}</Text>
            </View>
          ) : null}
          {place ? (
            <>
              <Text style={[st.overline, { marginTop: 10 }]}>{t('reports.locationHeading')}</Text>
              <View style={[z.rowCenter, st.detailLine]}>
                <ZIcon name="map-pin" size={14} color={C.tSecondary} />
                <Text style={[st.detailText, { marginLeft: 6 }]}>{place}</Text>
              </View>
            </>
          ) : null}
          {r.team?.length ? (
            <View style={[teamStyles.memberDivider, { marginTop: 10, paddingTop: 8 }]}>
              <Text style={st.overline}>{t('reports.teamHeading')}</Text>
              <TeamList team={r.team} />
            </View>
          ) : null}
        </View>
      ) : null}
    </View>
  );
}

const st = StyleSheet.create({
  /** Tiles wrap onto more lines when the Admin added levels; their labels wrap, never cut. */
  tiles: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginBottom: 12 },
  tile: { flexGrow: 1, flexBasis: '22%', minWidth: 72, backgroundColor: C.surface, borderColor: C.primaryEdge, borderWidth: 1, borderRadius: 12, paddingVertical: 10, paddingHorizontal: 8, alignItems: 'center' },
  tileCount: { fontSize: 20, fontWeight: '800', color: C.tPrimary },
  tileLabel: { fontSize: 11, fontWeight: '700', color: C.primaryText, marginTop: 2, textAlign: 'center' },
  search: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.surface, borderColor: C.primaryEdge, borderWidth: 1, borderRadius: 10, paddingHorizontal: 12, minHeight: 44 },
  searchInput: { flex: 1, marginLeft: 8, fontSize: 14, color: C.tPrimary },
  filters: { flexDirection: 'row', flexWrap: 'wrap', rowGap: 8, marginVertical: 10 },
  listHead: { marginTop: 4, marginBottom: 4, flexWrap: 'wrap', gap: 6 },
  month: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 14, marginBottom: 8 },
  monthTitle: { fontSize: 13, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.3, flexShrink: 1 },
  monthCount: { minWidth: 26, height: 20, borderRadius: 10, backgroundColor: C.primaryBg, paddingHorizontal: 8, alignItems: 'center', justifyContent: 'center' },
  monthCountText: { fontSize: 11, fontWeight: '800', color: C.primaryText },
  row: { backgroundColor: C.surface, borderRadius: 12, paddingVertical: 12, paddingHorizontal: 14, marginBottom: 8, borderColor: C.divider, borderWidth: 1 },
  rowOpen: { borderColor: C.primaryEdge },
  rowTop: { flexDirection: 'row', alignItems: 'flex-start', gap: 8 },
  rowName: { flex: 1, fontSize: 15, fontWeight: '700', color: C.tPrimary },
  rowMeta: { fontSize: 12, fontWeight: '500', color: C.tSecondary, marginTop: 4 },
  details: { borderTopColor: C.divider, borderTopWidth: 1, marginTop: 10, paddingTop: 10 },
  overline: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.8 },
  detailLine: { marginTop: 6, flexWrap: 'wrap' },
  detailText: { fontSize: 13, color: C.tSecondary, flexShrink: 1 },
  footer: { paddingTop: 8, paddingBottom: 16 },
  center: { textAlign: 'center' },
  loading: { justifyContent: 'center', marginTop: 10 },
  moreButton: { alignSelf: 'center', minWidth: 180, marginTop: 10 },
});
