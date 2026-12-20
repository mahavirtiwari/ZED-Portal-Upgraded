import React, { useMemo, useState } from 'react';
import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { colors, htmlToPlain, Icon, useAppText, ZedTextInput, type IconDefinition } from '@zed/shared';
import type { FacilitatorAgency } from '../api';

/** Material "search" (24 dp). */
const SEARCH_ICON: IconDefinition = {
  viewBox: [0, 0, 24, 24],
  paths: [
    {
      d: 'M15.5,14h-0.79l-0.28,-0.27C15.41,12.59 16,11.11 16,9.5 16,5.91 13.09,3 9.5,3S3,5.91 3,9.5 5.91,16 9.5,16c1.61,0 3.09,-0.59 4.23,-1.57l0.27,0.28v0.79l5,4.99L20.49,19l-4.99,-5zM9.5,14C7.01,14 5,11.99 5,9.5S7.01,5 9.5,5 14,7.01 14,9.5 11.99,14 9.5,14z',
      fill: '#7A8A93',
    },
  ],
};

/** Marks where the agency's name goes in the "Your application will go to …" line, so the name can be shown bold. */
const NAME_MARK = '\u0001';

/** The Admin's wording of a key (Admin → Texts) as plain text; '' when the Admin switched it off. */
export function usePlainText(key: string, fields?: Record<string, string | number | null | undefined>): string {
  const t = useAppText(key, fields);
  return t ? htmlToPlain(t.html).trim() : '';
}

/** "AA" for "ASSESSMENT AGENCY", "Q" for "QCI". */
export function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(w => /[A-Za-z0-9]/.test(w));
  return words
    .slice(0, 2)
    .map(w => (w.match(/[A-Za-z0-9]/)?.[0] ?? '').toUpperCase())
    .join('');
}

/**
 * 2026-11-14 (approved): the agencies an applicant assisted by a ZED Facilitator may choose (Documents Upload), with a
 * search box; the final submit allots the case straight to the chosen one (Msme/FinalSubmit facilitatorAgencyId).
 * 2026-12-20 (approved design): shown inside the "Before you submit" card: label with the count, a search box with an
 * icon, rows with a radio, initials, the name and the code in a chip, and a line naming the chosen agency. Every wording
 * is an Admin text (app.msme.evidences.agency.*).
 */
export function AgencyPicker({
  agencies,
  selected,
  onSelect,
  loading,
  error,
  onRetry,
}: {
  agencies: FacilitatorAgency[] | null;
  selected: string | null;
  onSelect: (userId: string) => void;
  loading: boolean;
  error: string | null;
  onRetry: () => void;
}) {
  const [search, setSearch] = useState('');
  const shown = useMemo(() => {
    const q = search.trim().toLowerCase();
    return (agencies ?? []).filter(a => !q || a.userName.toLowerCase().includes(q) || a.userId.toLowerCase().includes(q));
  }, [agencies, search]);
  const chosen = selected ? (agencies ?? []).find(a => a.userId === selected) ?? null : null;

  const label = usePlainText('app.msme.evidences.agency.label') || 'Assessment agency';
  const count = agencies?.length ?? 0;
  const countText = usePlainText(count === 1 ? 'app.msme.evidences.agency.countOne' : 'app.msme.evidences.agency.count', { Count: count });
  const placeholder = usePlainText('app.msme.evidences.agency.search') || 'Search by name or code';
  const loadingText = usePlainText('app.msme.evidences.agency.loading');
  const retryText = usePlainText('app.msme.evidences.agency.retry');
  const noneText = usePlainText('app.msme.evidences.agency.none');
  const noMatchText = usePlainText('app.msme.evidences.agency.noMatch');
  const chosenText = usePlainText('app.msme.evidences.agency.chosen', { Name: NAME_MARK, Code: chosen?.userId ?? '' });

  return (
    <View testID="agency-picker">
      <View style={styles.labelRow}>
        <Text style={styles.label}>
          {label} <Text style={styles.star}>*</Text>
        </Text>
        {agencies && countText ? (
          <Text style={styles.count} testID="agency-count">
            {countText}
          </Text>
        ) : null}
      </View>
      <View style={styles.search}>
        <Icon icon={SEARCH_ICON} size={18} />
        <ZedTextInput
          style={styles.searchInput}
          placeholder={placeholder}
          placeholderTextColor="#8A969D"
          value={search}
          onChangeText={setSearch}
          autoCorrect={false}
          accessibilityLabel={placeholder}
          testID="agency-search"
        />
      </View>
      {loading ? <Text style={styles.note}>{loadingText}</Text> : null}
      {error ? (
        <Pressable onPress={onRetry} accessibilityRole="button" testID="agency-retry">
          <Text style={styles.error}>
            {error} {retryText}
          </Text>
        </Pressable>
      ) : null}
      {!loading && !error && agencies && shown.length === 0 ? (
        <Text style={styles.note} testID="agency-empty">
          {agencies.length === 0 ? noneText : noMatchText}
        </Text>
      ) : null}
      {shown.length > 0 ? (
        <View style={styles.list}>
          <ScrollView style={styles.scroll} nestedScrollEnabled keyboardShouldPersistTaps="handled">
            {shown.map((a, i) => {
              const on = selected === a.userId;
              return (
                <Pressable
                  key={a.userId}
                  onPress={() => onSelect(a.userId)}
                  style={[styles.item, i > 0 && styles.itemDivider, on && styles.itemOn]}
                  accessibilityRole="radio"
                  accessibilityState={{ selected: on, checked: on }}
                  accessibilityLabel={`${a.userName}, ${a.userId}`}
                  testID={`agency-${a.userId}`}>
                  <View style={[styles.radio, on && styles.radioOn]}>{on ? <View style={styles.radioDot} /> : null}</View>
                  <View style={styles.avatar}>
                    <Text style={styles.avatarText}>{initialsOf(a.userName)}</Text>
                  </View>
                  <View style={styles.nameBox}>
                    <Text style={styles.name}>{a.userName}</Text>
                    <View style={styles.chip}>
                      <Text style={styles.chipText}>{a.userId}</Text>
                    </View>
                  </View>
                </Pressable>
              );
            })}
          </ScrollView>
        </View>
      ) : null}
      {chosen && chosenText ? (
        <View style={styles.chosen} testID="agency-chosen">
          <View style={styles.tick}>
            <Text style={styles.tickText}>✓</Text>
          </View>
          <Text style={styles.chosenText}>
            {chosenText.split(NAME_MARK).flatMap((part, i) =>
              i === 0
                ? [part]
                : [
                    <Text key={i} style={styles.chosenName}>
                      {chosen.userName}
                    </Text>,
                    part,
                  ],
            )}
          </Text>
        </View>
      ) : null}
    </View>
  );
}

const TEAL = '#1a7f78';
const TEAL_DARK = '#135e58';
const GREY = '#6b7680';

const styles = StyleSheet.create({
  labelRow: { flexDirection: 'row', alignItems: 'baseline', flexWrap: 'wrap', marginBottom: 8 },
  label: { flex: 1, minWidth: 150, fontSize: 14, fontWeight: 'bold', color: colors.black },
  star: { color: '#c0392b' },
  count: { fontSize: 12, fontWeight: '600', color: GREY, marginLeft: 8 },
  search: {
    flexDirection: 'row',
    alignItems: 'center',
    minHeight: 44,
    borderWidth: 1,
    borderColor: '#cfd8dc',
    borderRadius: 10,
    paddingHorizontal: 12,
    backgroundColor: '#fafbfc',
    marginBottom: 8,
  },
  searchInput: { flex: 1, fontSize: 14, color: colors.black, paddingVertical: 8, marginLeft: 8 },
  list: { borderWidth: 1, borderColor: '#e1e7ea', borderRadius: 10, overflow: 'hidden', backgroundColor: colors.white },
  scroll: { maxHeight: 220 },
  item: { flexDirection: 'row', alignItems: 'center', paddingHorizontal: 12, paddingVertical: 10, backgroundColor: colors.white },
  itemDivider: { borderTopWidth: 1, borderTopColor: '#eef2f3' },
  itemOn: { backgroundColor: '#eef8f6' },
  radio: { width: 20, height: 20, borderRadius: 10, borderWidth: 2, borderColor: '#9fb0b8', alignItems: 'center', justifyContent: 'center' },
  radioOn: { borderColor: TEAL },
  radioDot: { width: 10, height: 10, borderRadius: 5, backgroundColor: TEAL },
  avatar: { width: 34, height: 34, borderRadius: 17, backgroundColor: '#e1f2ef', alignItems: 'center', justifyContent: 'center', marginLeft: 10 },
  avatarText: { color: TEAL_DARK, fontWeight: 'bold', fontSize: 12 },
  nameBox: { flex: 1, minWidth: 0, marginLeft: 10, alignItems: 'flex-start' },
  name: { fontSize: 14, fontWeight: 'bold', color: colors.black, lineHeight: 19 },
  chip: { marginTop: 3, backgroundColor: '#eef1f3', borderRadius: 4, paddingHorizontal: 6, paddingVertical: 1 },
  chipText: { fontSize: 12, fontWeight: '600', color: '#4a5560' },
  note: { color: GREY, fontSize: 12, marginBottom: 8 },
  error: { color: colors.error, fontSize: 12, paddingVertical: 8 },
  chosen: {
    flexDirection: 'row',
    alignItems: 'center',
    marginTop: 10,
    paddingHorizontal: 12,
    paddingVertical: 10,
    borderWidth: 1,
    borderColor: '#b9ddd7',
    borderRadius: 10,
    backgroundColor: '#eef8f6',
  },
  tick: { width: 22, height: 22, borderRadius: 11, backgroundColor: TEAL, alignItems: 'center', justifyContent: 'center', marginRight: 10 },
  tickText: { color: colors.white, fontSize: 12, fontWeight: 'bold' },
  chosenText: { flex: 1, fontSize: 13, color: colors.black, lineHeight: 18 },
  chosenName: { color: TEAL_DARK, fontWeight: 'bold' },
});
