import React from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import { htmlToPlain, useAppText } from '@zed/shared';
import type { Option } from '../models';

/**
 * 2026-12-20 (approved design, msme-app-requirements-design.html; the user: "only 2 requirements are there, and further sub
 * requirement means checkpoints. The UI is not resembling the same"): a requirement shown once, its number ("1.1") and name in
 * the head, its checkpoints numbered 1, 2… inside it, sub-points as bullets. Before, every checkpoint was its own box carrying
 * the requirement's number, so 1.1 and 1.2 appeared once per checkpoint and the requirement's name never showed. Used by
 * Certification Requirements (teal) and the NC screens (amber). No coloured side or top stripe: a tint and a thin border.
 */

/** "1.1": the parameter's number and the requirement's code (a number without leading zeros), else its position. */
export function requirementNo(major: string, code: string | null | undefined, index: number): string {
  const c = (code ?? '').trim();
  const minor = !c ? String(index + 1) : /^\d+$/.test(c) ? String(Number(c)) : c;
  return `${major}.${minor}`;
}

/**
 * The checkpoints an NC screen shows (the user: "only show the relevant NC section on which NC raised. All checkpoints are not
 * need to show"): those the round raised (`ncRaised`, GetNcDetailsByType since 2026-12-20); every checkpoint when none is
 * marked (an older server or round, NC details kept on the phone before), so a requirement is never shown empty. Each keeps
 * its number in the requirement.
 */
export function ncCheckpoints(options: Option[] | null | undefined): Array<{ option: Option; no: number }> {
  const all = (options ?? []).map((option, i) => ({ option, no: i + 1 }));
  const raised = all.filter(x => x.option.ncRaised === true);
  return raised.length > 0 ? raised : all;
}

export type RequirementTone = 'teal' | 'amber';

const TONES = {
  teal: { tint: '#f5fafa', border: '#cfe3e2', list: '#e1ecec' },
  amber: { tint: '#fffaf0', border: '#f0d9a8', list: '#f3e5c6' },
} as const;

/** The parameter around its requirements ("1. Leadership"): the dark head, as on Certification Requirements before. */
export function ParameterBlock({ title, children, testID }: { title: string; children: React.ReactNode; testID?: string }) {
  return (
    <View style={styles.parameter} testID={testID}>
      <Text style={styles.parameterHead}>{title}</Text>
      {children}
    </View>
  );
}

export function RequirementCard({
  no,
  name,
  checkpoints,
  tone,
  headRight,
  footer,
  style,
  testID,
}: {
  no: string;
  /** The requirement's name (Admin's text); absent from an older server: the number alone. */
  name?: string | null;
  checkpoints: Array<{ option: Option; no: number }>;
  tone: RequirementTone;
  /** At the head's right: the requirement's video button, the NC's Open / Submitted chip. */
  headRight?: React.ReactNode;
  /** Below the checkpoints: the NC list's "View NC" row. */
  footer?: React.ReactNode;
  style?: object;
  testID?: string;
}) {
  const labelText = useAppText('app.msme.requirements.checkpointsLabel', { Count: checkpoints.length });
  const label = labelText ? htmlToPlain(labelText.html).trim() : '';
  const colours = TONES[tone];
  const title = name?.trim();
  return (
    <View style={[styles.card, { backgroundColor: colours.tint, borderColor: colours.border }, style]} testID={testID}>
      <View style={styles.head}>
        <Text style={styles.no}>{no}</Text>
        <Text style={styles.name}>{title ?? ''}</Text>
        {headRight}
      </View>
      {label && checkpoints.length > 0 ? <Text style={styles.label}>{label}</Text> : null}
      {checkpoints.length > 0 ? (
        <View style={[styles.list, { borderTopColor: colours.list }]}>
          {checkpoints.map(({ option, no: n }, i) => (
            <View key={`${option.id}-${i}`} style={[styles.checkpoint, i > 0 && styles.checkpointDivider]} testID={`checkpoint-${option.id}`}>
              <View style={styles.cpNo}>
                <Text style={styles.cpNoText}>{String(n)}</Text>
              </View>
              <View style={styles.cpBody}>
                <Text style={styles.cpText}>{option.label ?? ''}</Text>
                {(option.subOptions ?? []).map((s, j) => (
                  <View key={`${s.id}-${j}`} style={styles.subRow}>
                    <Text style={styles.subText}>•</Text>
                    <Text style={[styles.subText, styles.subBody]}>{s.label ?? ''}</Text>
                  </View>
                ))}
              </View>
            </View>
          ))}
        </View>
      ) : null}
      {footer}
    </View>
  );
}

/** The NC list's chip: the requirement still open, or answered. */
export function NcStatusChip({ submitted }: { submitted: boolean }) {
  const open = useAppText('app.msme.nc.statusOpen');
  const done = useAppText('app.msme.nc.statusSubmitted');
  const resolved = submitted ? done : open;
  const text = resolved ? htmlToPlain(resolved.html).trim() : '';
  if (!text) return null;
  return (
    <Text style={[styles.chip, submitted ? styles.chipDone : styles.chipOpen]} testID={submitted ? 'nc-chip-submitted' : 'nc-chip-open'}>
      {text}
    </Text>
  );
}

/** The NC list's "View NC ›" row at the bottom of a requirement card. */
export function ViewNcRow({ onPress, testID }: { onPress: () => void; testID?: string }) {
  const resolved = useAppText('app.msme.nc.viewNc');
  const text = (resolved ? htmlToPlain(resolved.html).trim() : '') || 'View NC';
  return (
    <Pressable style={({ pressed }) => [styles.viewNc, pressed && styles.pressed]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <Text style={styles.viewNcText}>{text}</Text>
      <Text style={styles.viewNcArrow}>›</Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  parameter: { borderWidth: 1, borderColor: '#d5d9dd', borderRadius: 10, padding: 8, marginTop: 14, backgroundColor: '#ffffff' },
  parameterHead: {
    backgroundColor: '#3A3B3D',
    color: '#ffffff',
    fontSize: 17,
    fontWeight: 'bold',
    paddingHorizontal: 12,
    paddingVertical: 10,
    borderRadius: 8,
  },
  card: { borderWidth: 1, borderRadius: 10, marginTop: 10, overflow: 'hidden' },
  head: { flexDirection: 'row', alignItems: 'flex-start', paddingHorizontal: 10, paddingTop: 10, paddingBottom: 8 },
  no: {
    backgroundColor: '#3a9a98',
    color: '#ffffff',
    fontWeight: 'bold',
    fontSize: 13,
    borderRadius: 5,
    paddingHorizontal: 7,
    paddingVertical: 3,
    marginTop: 1,
    marginRight: 10,
    overflow: 'hidden',
    flexShrink: 0,
  },
  name: { flex: 1, fontSize: 15, fontWeight: 'bold', lineHeight: 20, color: '#17363a' },
  label: { fontSize: 12, fontWeight: 'bold', letterSpacing: 0.4, textTransform: 'uppercase', color: '#5b6b70', paddingHorizontal: 12, paddingBottom: 4 },
  list: { backgroundColor: '#ffffff', borderTopWidth: 1 },
  checkpoint: { flexDirection: 'row', paddingHorizontal: 12, paddingVertical: 9 },
  checkpointDivider: { borderTopWidth: 1, borderTopColor: '#eef2f3' },
  cpNo: {
    width: 22,
    height: 22,
    borderRadius: 11,
    backgroundColor: '#e6f1f1',
    alignItems: 'center',
    justifyContent: 'center',
    marginTop: 1,
    marginRight: 10,
    flexShrink: 0,
  },
  cpNoText: { color: '#2f7c7a', fontSize: 12, fontWeight: 'bold' },
  cpBody: { flex: 1 },
  cpText: { fontSize: 14, lineHeight: 20, color: '#1d2327' },
  subRow: { flexDirection: 'row', marginTop: 3, paddingLeft: 6 },
  subText: { fontSize: 13, lineHeight: 18, color: '#3c474e' },
  subBody: { flex: 1, marginLeft: 6 },
  chip: { fontSize: 12, fontWeight: 'bold', borderRadius: 12, paddingHorizontal: 9, paddingVertical: 3, marginTop: 2, marginLeft: 8, overflow: 'hidden', flexShrink: 0 },
  chipOpen: { backgroundColor: '#fdecc8', color: '#7a4b00' },
  chipDone: { backgroundColor: '#dff3e4', color: '#1f6b36' },
  viewNc: {
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'space-between',
    paddingHorizontal: 12,
    paddingVertical: 11,
    backgroundColor: '#ffffff',
    borderTopWidth: 1,
    borderTopColor: '#f3e5c6',
  },
  pressed: { opacity: 0.6 },
  viewNcText: { fontSize: 14, fontWeight: 'bold', color: '#22313a' },
  viewNcArrow: { fontSize: 20, color: '#7a8590' },
});
