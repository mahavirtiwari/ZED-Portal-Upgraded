import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Pressable, RefreshControl, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, useNavigation, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import {
  byCompletedMonth,
  COMPLETED_LEVELS,
  COMPLETED_PAGE,
  formatDate,
  keyOf,
  nameOf,
  visitRange,
  type CompletedCase,
  type CompletedQuery,
} from '../portfolio';
import { C, Card, Chip, EmptyState, LevelBadge, levelOf, SectionLabel, Strip, useBottomInset, z, ZButton, ZIcon, ZScroll } from '../ui/zed';
import { MilestoneBadge, TeamPopup } from './HomeScreen';

/** The wait after the last key of the search before the server is asked (the search runs on the server). */
export const SEARCH_DELAY_MS = 400;

type Failure = { kind: 'offline' | 'failed'; message?: string | null; more: boolean };

/**
 * 2026-12-04 (approved): the "Completed" list of My cases. A consultant can have more than a hundred completed milestones,
 * so they come from the server (SA/CompletedCases), 20 at a time with "Load 20 more", searched (ZED ID or unit name) and
 * filtered (year of the completed date, level) there, grouped by the month they were completed. A row opens the case's
 * details read-only; there is no report or PDF here. Offline or on an error the message says so with Retry, and the rows
 * already loaded stay.
 */
export function CompletedCases({ chips }: { chips: React.ReactNode }) {
  const app = useSa();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const [query, setQuery] = useState('');
  const [search, setSearch] = useState('');
  const [year, setYear] = useState<number | null>(null);
  const [level, setLevel] = useState<string | null>(null);
  const [cases, setCases] = useState<CompletedCase[]>([]);
  const [total, setTotal] = useState<number | null>(null);
  const [years, setYears] = useState<number[]>([]);
  const [loading, setLoading] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [team, setTeam] = useState<CompletedCase | null>(null);
  /** The latest request: an answer to an earlier one (other search or filter) is dropped. */
  const latest = useRef(0);
  const loaded = useRef<CompletedCase[]>([]);
  loaded.current = cases;

  // The search goes to the server a moment after the last key.
  useEffect(() => {
    const timer = setTimeout(() => setSearch(query.trim()), SEARCH_DELAY_MS);
    return () => clearTimeout(timer);
  }, [query]);

  const load = useCallback(
    async (more: boolean) => {
      const saId = app.assessor?.assessorId;
      if (!saId) return;
      const id = ++latest.current;
      const request: CompletedQuery = { offset: more ? loaded.current.length : 0, search, year, level };
      setLoading(true);
      setFailure(null);
      try {
        if (!(await isNetworkAvailable())) {
          if (id === latest.current) setFailure({ kind: 'offline', more });
          return;
        }
        const r = await app.api.completedCases(saId, request);
        if (id !== latest.current) return;
        if (!r || String(r.status ?? '') !== '1' || !Array.isArray(r.cases)) {
          setFailure({ kind: 'failed', message: r?.errorMessage, more });
          return;
        }
        const page = r.cases;
        setCases(more ? [...loaded.current, ...page.filter(c => !loaded.current.some(x => sameRow(x, c)))] : page);
        setTotal(typeof r.total === 'number' ? r.total : null);
        if (!more && Array.isArray(r.years)) setYears(r.years);
      } catch {
        if (id === latest.current) setFailure({ kind: 'failed', more });
      } finally {
        if (id === latest.current) setLoading(false);
      }
    },
    [app, search, year, level],
  );

  // The first page again whenever the search or a filter changes.
  useEffect(() => {
    load(false);
  }, [load]);

  const onRefresh = async () => {
    setRefreshing(true);
    try {
      await load(false);
    } finally {
      setRefreshing(false);
    }
  };

  const remaining = total == null ? 0 : Math.max(0, total - cases.length);
  const filtered = !!search || year != null || level != null;
  const failureText = failure ? (failure.kind === 'offline' ? t('completed.offline') : failure.message?.trim() || t('completed.failed')) : '';
  const failureCard = failure ? (
    <Card style={st.failure} testID="completed-error">
      <View style={z.rowCenter}>
        <ZIcon name={failure.kind === 'offline' ? 'wifi-off' : 'alert'} size={18} color={C.danger} />
        <Text style={st.failureText}>{failureText}</Text>
      </View>
      <ZButton title={t('common.retry')} icon="sync" variant="outline" small onPress={() => load(failure.more)} style={{ marginTop: 10, alignSelf: 'flex-start' }} testID="completed-retry" />
    </Card>
  ) : null;

  return (
    <ZScroll
      contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}
      refreshControl={<RefreshControl refreshing={refreshing} onRefresh={onRefresh} colors={[C.primary]} />}
      keyboardShouldPersistTaps="handled"
      testID="completed-list"
    >
      <View style={st.search}>
        <ZIcon name="search" size={18} color={C.tMuted} />
        <ZedTextInput
          value={query}
          onChangeText={setQuery}
          placeholder={t('cases.search')}
          placeholderTextColor={C.tMuted}
          style={st.searchInput}
          autoCapitalize="none"
          returnKeyType="search"
          onSubmitEditing={() => setSearch(query.trim())}
          testID="completed-search"
        />
      </View>
      {chips}
      <View style={st.chips}>
        <Chip label={t('completed.allYears')} active={year == null} onPress={() => setYear(null)} testID="completed-year-all" />
        {years.map(y => (
          <Chip key={y} label={String(y)} active={year === y} onPress={() => setYear(y)} testID={`completed-year-${y}`} />
        ))}
      </View>
      <View style={[st.chips, { marginBottom: 14 }]}>
        <Chip label={t('completed.allLevels')} active={level == null} onPress={() => setLevel(null)} testID="completed-level-all" />
        {COMPLETED_LEVELS.map(l => (
          <Chip key={l} label={levelOf(l) ? t(levelOf(l)!.labelKey) : l} active={level === l} onPress={() => setLevel(l)} testID={`completed-level-${l.toLowerCase()}`} />
        ))}
      </View>

      {failure && !failure.more ? failureCard : null}
      {total != null && cases.length ? <Text style={[z.muted, { marginBottom: 4 }]} testID="completed-shown">{t('completed.shown', { Shown: cases.length, Total: total })}</Text> : null}

      {byCompletedMonth(cases).map(g => (
        <View key={g.key} testID={`completed-month-${g.key}`}>
          <SectionLabel label={g.month ? t('completed.monthHeading', { Month: g.month, Year: g.year }) : t('completed.noDate')} />
          {g.cases.map(c => (
            <CompletedRow key={rowKey(c)} c={c} onTeam={setTeam} onOpen={() => nav.push('CaseDetail', { key: keyOf(c), completed: c })} />
          ))}
        </View>
      ))}

      {loading && !refreshing ? <Text style={[z.muted, st.centre]} testID="completed-loading">{t('completed.loading')}</Text> : null}
      {failure && failure.more ? failureCard : null}
      {!loading && !failure && total != null && cases.length === 0 ? (
        filtered ? (
          <EmptyState icon="search" headline={t('cases.noMatchHeadline')} lines={[t('cases.noMatchText')]} testID="completed-no-match" />
        ) : (
          <EmptyState icon="clipboard" headline={t('completed.emptyHeadline')} lines={[t('completed.emptyText')]} testID="completed-empty" />
        )
      ) : null}
      {remaining > 0 && !loading && !failure ? (
        <ZButton
          title={t('completed.loadMore', { Count: Math.min(COMPLETED_PAGE, remaining) })}
          icon="chevron-down"
          variant="outline"
          onPress={() => load(true)}
          style={{ marginTop: 8 }}
          testID="completed-load-more"
        />
      ) : null}
      {remaining === 0 && total != null && cases.length > 0 && !loading ? <Strip tone="success" icon="check" text={t('completed.allLoaded')} /> : null}
      {team ? <TeamPopup a={team} onClose={() => setTeam(null)} /> : null}
    </ZScroll>
  );
}

const rowKey = (c: CompletedCase) => `${keyOf(c)}|${c.milestone ?? ''}`;
const sameRow = (a: CompletedCase, b: CompletedCase) => rowKey(a) === rowKey(b);

/** One completed milestone: the unit and ZED ID, level, milestone, visit dates, team and completed date; tap for details. */
function CompletedRow({ c, onTeam, onOpen }: { c: CompletedCase; onTeam: (c: CompletedCase) => void; onOpen: () => void }) {
  const t = useT();
  const id = `${c.zedId}-${c.milestone ?? ''}`;
  const teamSize = c.team?.length ?? 0;
  const visit = visitRange(c);
  return (
    <Card onPress={onOpen} testID={`completed-${id}`}>
      <View style={[z.rowBetween, { gap: 8 }]}>
        <Text style={[z.idText, st.shrink]}>{c.zedId}</Text>
        <LevelBadge certification={c.certificationType} small />
      </View>
      <Text style={[z.h2, { marginTop: 6 }]}>{nameOf(c)}</Text>
      <View style={[z.rowCenter, { marginTop: 6, flexWrap: 'wrap', gap: 8 }]}>
        {c.milestone ? <MilestoneBadge no={c.milestone} /> : null}
        {c.milestoneLabel ? <Text style={[z.sub, st.shrink]}>{c.milestoneLabel}</Text> : null}
      </View>
      {visit ? (
        <View style={[z.rowCenter, st.meta]}>
          <ZIcon name="calendar" size={14} color={C.tSecondary} />
          <Text style={st.metaText}>{t('completed.visit', { Range: visit })}</Text>
        </View>
      ) : null}
      <View style={[z.rowBetween, st.meta, { flexWrap: 'wrap', gap: 8 }]}>
        <View style={[z.rowCenter, st.shrink]}>
          <ZIcon name="check" size={14} color={C.tSecondary} />
          <Text style={st.metaText} testID={`completed-date-${id}`}>
            {t('completed.completedOn', { Date: formatDate(c.completedDate) })}
          </Text>
        </View>
        {teamSize > 0 ? (
          <Pressable style={st.teamChip} onPress={() => onTeam(c)} testID={`team-${id}`}>
            <ZIcon name="users" size={13} color={C.primaryDark} />
            <Text style={st.teamText}>{t('card.team', { Count: teamSize })}</Text>
            <ZIcon name="chevron-right" size={12} color={C.primaryDark} />
          </Pressable>
        ) : null}
      </View>
    </Card>
  );
}

const st = StyleSheet.create({
  search: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.surface, borderColor: C.primaryEdge, borderWidth: 1, borderRadius: 10, paddingHorizontal: 12, minHeight: 44 },
  searchInput: { flex: 1, marginLeft: 8, fontSize: 14, color: C.tPrimary },
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 4, marginBottom: 6 },
  meta: { marginTop: 8 },
  metaText: { fontSize: 13, color: C.tSecondary, marginLeft: 6, flexShrink: 1 },
  shrink: { flexShrink: 1 },
  teamChip: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.primaryBg, borderRadius: 12, paddingHorizontal: 8, paddingVertical: 3, gap: 4 },
  teamText: { color: C.primaryDark, fontSize: 11, fontWeight: '700' },
  failure: { borderColor: C.danger, borderWidth: 1 },
  failureText: { flex: 1, marginLeft: 8, fontSize: 13, color: C.tPrimary },
  centre: { textAlign: 'center', marginVertical: 12 },
});
