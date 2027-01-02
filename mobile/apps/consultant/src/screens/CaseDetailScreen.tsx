import React, { useState } from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { useBackHandler, useFocusEffect, useNavigation, useRoute, useUi } from '@zed/shared';
import { useCallback } from 'react';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { canOpenCase, finishedByCo, formatDate, formatRange, keyOf, visitRange, labelOf, milestoneLabel, milestonesOf, nameOf, placeOf, roleOf, toneOf, type CompletedCase, type MilestoneInfo } from '../portfolio';
import { Badge, C, Card, EmptyState, HeroHeader, LevelBadge, Page, ProgressBar, SectionLabel, Strip, SubmitButton, useBottomInset, z, ZIcon, ZScroll } from '../ui/zed';
import { openMap, openMilestone } from './assessmentActions';
import { caseProgress, currentCopy, stageOf, statusLabel, TeamList, useStored } from './HomeScreen';

/**
 * 06 Case Detail (redesign): the unit and its milestones; the current milestone opens its page (the legacy company
 * profile + dashboard). Earlier milestones show as done, later ones locked, as the server lists them.
 * 2026-12-04 (approved): a completed milestone of the Completed list (`completed`, as SA/CompletedCases answered it) shows
 * read-only: no Open button, nothing on the phone is read or changed, and no report or PDF.
 */
export function CaseDetailScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const bottomInset = useBottomInset();
  const { params } = useRoute<{ key: string; completed?: CompletedCase }>();
  const [revision, setRevision] = useState(0);
  const readOnly = !!params.completed;
  const a = params.completed ?? app.assessments.find(x => keyOf(x) === params.key) ?? null;
  const list = React.useMemo(() => (a && !readOnly ? [a] : []), [a, readOnly]);
  const stored = useStored(app, list, revision);

  useBackHandler(() => {
    nav.pop();
    return true;
  });

  // Back from the milestone page: its progress is read again.
  useFocusEffect(
    useCallback(() => {
      setRevision(r => r + 1);
    }, []),
  );

  if (!a) {
    return (
      <Page testID="case-detail">
        <HeroHeader title={t('caseDetail.notFound.title')} onBack={() => nav.pop()} />
        <EmptyState icon="clipboard" headline={t('caseDetail.notFound.headline')} lines={[t('caseDetail.notFound.text')]} />
      </Page>
    );
  }

  const d = readOnly ? undefined : stored[a.zedId];
  const copy = currentCopy(a, d);
  const progress = caseProgress(copy);
  const milestones = milestonesOf(a);
  const current = a.milestone ?? milestones.find(m => m.status === 'current')?.no ?? null;
  const address = a.address || placeOf(a);
  const canOpen = canOpenCase(a, !!copy);

  const card = (m: MilestoneInfo) => {
    const isCurrent = m.no === current;
    const status = m.status === 'done' ? t('caseDetail.milestone.completed') : isCurrent ? statusLabel(a, d, t) : m.status === 'locked' ? t('caseDetail.milestone.locked') : (m.status ?? '');
    const tone = m.status === 'done' ? 'success' : isCurrent ? toneOf(stageOf(a, d)) : 'neutral';
    const ratio = m.status === 'done' ? 1 : isCurrent ? progress.ratio : 0;
    return (
      <Card key={m.no} style={isCurrent ? st.current : undefined} testID={`milestone-${m.no}`}>
        <View style={z.rowBetween}>
          <Badge label={milestoneLabel(m.no, t)} tone="primary" small />
          {status ? <Badge label={status} tone={tone} small /> : null}
        </View>
        {m.label ? <Text style={[z.sub, { marginTop: 6 }]}>{m.label}</Text> : null}
        <View style={[z.rowCenter, { marginTop: 10 }]}>
          <View style={{ flex: 1 }}>
            <ProgressBar value={ratio} color={m.status === 'locked' ? C.tMuted : undefined} />
          </View>
          <Text style={st.count}>{isCurrent && progress.total ? `${progress.done}/${progress.total}` : m.status === 'done' ? t('caseDetail.milestone.done') : ''}</Text>
        </View>
      </Card>
    );
  };

  const rows: Array<[string, string | null | undefined]> = [
    [t('caseDetail.zedId'), a.zedId],
    [t('caseDetail.level'), a.levelName || a.certificationType],
    [t('caseDetail.role'), roleOf(a.userType === 1 || a.role === 'Lead' ? 1 : 2, t)],
    [t('caseDetail.visit'), visitRange(a)],
  ];
  if (readOnly && params.completed) {
    rows.splice(2, 0, [t('caseDetail.milestone'), [milestoneLabel(a.milestone, t), params.completed.milestoneLabel].filter(Boolean).join(' · ')]);
    rows.push([t('caseDetail.completedOn'), formatDate(params.completed.completedDate)]);
  }

  return (
    <Page testID="case-detail">
      <HeroHeader title={nameOf(a)} subtitle={a.zedId} onBack={() => nav.pop()} />
      {/* 2026-12-04: the last card scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        {readOnly ? <Strip tone="success" icon="check" text={t('caseDetail.readOnly')} /> : null}
        <Card>
          <Text style={st.overline}>{t('caseDetail.unitDetails')}</Text>
          {rows
            .filter(([, v]) => !!v)
            .map(([label, value]) => (
              <View key={label} style={st.kv}>
                <Text style={z.muted}>{label}</Text>
                <Text style={st.kvValue}>{value}</Text>
              </View>
            ))}
          <View style={{ flexDirection: 'row', marginTop: 8 }}>
            <LevelBadge certification={a.certificationType} small />
          </View>
          {address ? (
            <Pressable style={[z.rowCenter, st.address]} onPress={() => openMap(ui, t, address, a.latitude, a.longitude)} testID="case-address">
              <ZIcon name="map-pin" size={16} color={C.primary} />
              <Text style={st.addressText}>{address}</Text>
              <ZIcon name="chevron-right" size={16} color={C.primary} />
            </Pressable>
          ) : null}
        </Card>

        <SectionLabel label={t('caseDetail.milestoneProgress')} />
        {milestones.length ? milestones.map(card) : <Text style={z.muted}>{labelOf(a, t)}</Text>}

        {a.team?.length ? (
          <>
            <SectionLabel label={t('caseDetail.team')} />
            <Card>
              <TeamList team={a.team} />
            </Card>
          </>
        ) : null}

        {!readOnly && d && d !== copy ? (
          <Strip tone="warning" icon="info" text={t('caseDetail.earlierMilestone')} />
        ) : null}

        {current && !readOnly && !finishedByCo(a) ? (
          <SubmitButton
            title={t('caseDetail.open', { Milestone: milestoneLabel(current, t) })}
            ready={canOpen}
            onPress={() => (canOpen ? openMilestone(app, ui, nav, a) : ui.showAlert(t('caseDetail.cannotOpen')))}
            style={{ marginTop: 16 }}
            testID="open-milestone"
          />
        ) : null}
      </ZScroll>
    </Page>
  );
}

const st = StyleSheet.create({
  overline: { fontSize: 11, fontWeight: '700', color: C.tMuted, letterSpacing: 0.8, marginBottom: 6 },
  kv: { flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 4, gap: 12 },
  kvValue: { fontSize: 13, fontWeight: '700', color: C.tPrimary, flexShrink: 1, textAlign: 'right' },
  address: { marginTop: 12, paddingTop: 12, borderTopColor: C.divider, borderTopWidth: 1, gap: 8 },
  addressText: { flex: 1, color: C.primaryDark, fontWeight: '700', fontSize: 13 },
  current: { borderColor: C.primary, borderWidth: 1.5 },
  count: { width: 52, textAlign: 'right', fontSize: 13, fontWeight: '700', color: C.primaryDark },
});
