import React, { useEffect, useState } from 'react';
import { Modal, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { useUi, ZedTextInput } from '@zed/shared';
import { useSa } from '../app/context';
import type { ClearSection } from '../clearData';
import { useT, type T } from '../content/texts';
import { nameOf, type AssessmentSummary } from '../portfolio';
import { Badge, C, Sheet, z, ZButton, ZIcon } from '../ui/zed';
import { TYPE_TO_CONFIRM } from './assessmentActions';

type Step = 'pick' | 'confirm' | 'everything';

/**
 * 2026-11-18: the case card's "Clear data" (design Common_04c_Dashboard_ClearData): one row per section of the milestone the
 * phone holds data for, with what it holds and an "Unsynced" mark; only the ticked sections are removed, after a
 * confirmation that asks for a tick when any of them holds unsynced work. "Remove everything" is the earlier one-step clear,
 * confirmed by typing CLEAR when anything is unsynced.
 */
export function ClearDataSheet({ a, onClose, onCleared }: { a: AssessmentSummary; onClose: () => void; onCleared: () => void }) {
  const app = useSa();
  const ui = useUi();
  const t = useT();
  const [sections, setSections] = useState<ClearSection[] | null>(null);
  const [selected, setSelected] = useState<string[]>([]);
  const [step, setStep] = useState<Step>('pick');
  const [understood, setUnderstood] = useState(false);
  const [typed, setTyped] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let alive = true;
    app
      .dataSections(a.zedId)
      .then(list => alive && setSections(list))
      .catch(() => alive && setSections([]));
    return () => {
      alive = false;
    };
  }, [app, a.zedId]);

  const list = sections ?? [];
  // 2026-12-04: the sections before the opening meeting are listed locked once the server has the meeting (clearData.PRE_MEETING).
  const selectable = list.filter(s => !s.locked);
  const anyLocked = selectable.length < list.length;
  const chosen = selectable.filter(s => selected.includes(s.id));
  const unsentChosen = chosen.filter(s => s.unsent);
  const anyUnsent = selectable.some(s => s.unsent);
  const allSelected = selectable.length > 0 && chosen.length === selectable.length;

  const toggle = (id: string) => setSelected(sel => (sel.includes(id) ? sel.filter(x => x !== id) : [...sel, id]));
  const toggleAll = () => setSelected(allSelected ? [] : selectable.map(s => s.id));
  const back = () => {
    setStep('pick');
    setUnderstood(false);
    setTyped('');
  };

  const clearSelected = async () => {
    if (busy || chosen.length === 0) return;
    setBusy(true);
    let ok = false;
    try {
      ok = await app.clearSections(a.zedId, chosen.map(s => s.id));
    } catch {
      ok = false;
    } finally {
      setBusy(false);
    }
    ui.toast(ok ? (chosen.length === 1 ? t('clearData.sectionsCleared.one') : t('clearData.sectionsCleared.other', { Count: chosen.length })) : t('clearData.failed'));
    if (ok) onCleared();
    onClose();
  };

  const clearEverything = async () => {
    if (busy) return;
    setBusy(true);
    let ok = false;
    try {
      ok = await app.deleteStoredAssessment(a.zedId);
    } catch {
      ok = false;
    } finally {
      setBusy(false);
    }
    ui.toast(ok ? t('clearData.everythingCleared') : t('clearData.failed'));
    if (ok) onCleared();
    onClose();
  };

  return (
    <Modal transparent animationType="fade" onRequestClose={step === 'pick' ? onClose : back} visible>
      <Sheet testID="clear-data">
        <View style={[z.rowBetween, { alignItems: 'flex-start' }]}>
          <View style={{ flex: 1, paddingRight: 12 }}>
            <Text style={st.overline}>{t('clearData.overline')}</Text>
            <Text style={[z.h2, { marginTop: 6 }]} testID="clear-data-name">
              {nameOf(a)}
            </Text>
          </View>
          <Pressable style={st.close} onPress={onClose} hitSlop={8} accessibilityRole="button" accessibilityLabel={t('common.close')} testID="clear-data-close">
            <ZIcon name="close" size={16} color={C.tSecondary} />
          </Pressable>
        </View>

        {step === 'pick' ? (
          <>
            <Text style={[z.sub, { marginTop: 6 }]}>{t('clearData.subtitle')}</Text>
            {sections == null ? (
              <Text style={[z.muted, { marginVertical: 18 }]}>{t('clearData.reading')}</Text>
            ) : list.length === 0 ? (
              <Text style={[z.sub, { marginVertical: 18 }]} testID="clear-data-empty">
                {t('clearData.nothingKept')}
              </Text>
            ) : (
              <>
                <View style={[z.rowBetween, { marginTop: 14, marginBottom: 8 }]}>
                  <Text style={st.counter} testID="clear-count">{t('clearData.selectedCount', { Selected: chosen.length, Total: selectable.length })}</Text>
                  <Pressable onPress={toggleAll} hitSlop={8} accessibilityRole="button" testID="clear-select-all">
                    <Text style={st.link}>{allSelected ? t('clearData.clearSelection') : t('clearData.selectAll')}</Text>
                  </Pressable>
                </View>
                <ScrollView style={{ maxHeight: 340 }} nestedScrollEnabled>
                  {list.map(s => (
                    <SectionRow key={s.id} t={t} s={s} on={!s.locked && selected.includes(s.id)} onPress={() => toggle(s.id)} />
                  ))}
                </ScrollView>
              </>
            )}
            {anyUnsent ? <Warning text={t('clearData.unsyncedWarning')} testID="clear-unsynced-warning" /> : null}
            <View style={st.buttons}>
              <ZButton title={t('common.cancel')} variant="ghost" onPress={onClose} style={{ flex: 1 }} testID="clear-cancel" />
              <ZButton title={t('clearData.clearSelected')} variant="danger" disabled={chosen.length === 0} onPress={() => setStep('confirm')} style={{ flex: 1.2 }} testID="clear-selected" />
            </View>
            {selectable.length > 0 ? (
              <Pressable style={st.everything} onPress={() => setStep('everything')} accessibilityRole="button" testID="clear-everything">
                <Text style={st.everythingText}>{t('clearData.everythingLink')}</Text>
              </Pressable>
            ) : null}
          </>
        ) : null}

        {step === 'confirm' ? (
          <View style={{ flexShrink: 1 }} testID="clear-confirm-step">
            <Text style={[z.title, { marginTop: 14 }]}>{chosen.length === 1 ? t('clearData.confirm.title.one') : t('clearData.confirm.title.other', { Count: chosen.length })}</Text>
            {/* 2026-12-04: a long list of sections scrolls; the buttons stay on the screen. */}
            <ScrollView style={{ marginTop: 8, flexGrow: 0, flexShrink: 1 }} nestedScrollEnabled>
              {chosen.map(s => (
                <View key={s.id} style={[z.rowBetween, { paddingVertical: 4 }]}>
                  <Text style={[z.body, { flex: 1 }]}>{`• ${s.title}`}</Text>
                  {s.unsent ? <Badge label={t('clearData.unsyncedBadge')} tone="warning" small /> : null}
                </View>
              ))}
            </ScrollView>
            <Text style={[z.sub, { marginTop: 8 }]}>{t('clearData.confirm.text')}</Text>
            {unsentChosen.length ? (
              <>
                <Warning
                  text={`${unsentChosen.length === 1 ? t('clearData.confirm.unsynced.one') : t('clearData.confirm.unsynced.other', { Count: unsentChosen.length })} ${t('clearData.unsyncedWarning')}`}
                  testID="clear-confirm-warning"
                />
                <Tick on={understood} onPress={() => setUnderstood(u => !u)} label={t('clearData.confirm.understandLoss')} testID="clear-understand" />
              </>
            ) : null}
            <View style={st.buttons}>
              <ZButton title={t('common.back')} variant="ghost" onPress={back} style={{ flex: 1 }} testID="clear-back" />
              <ZButton
                title={t('clearData.confirm.clear')}
                variant="danger"
                disabled={busy || (unsentChosen.length > 0 && !understood)}
                onPress={clearSelected}
                style={{ flex: 1.2 }}
                testID="clear-confirm"
              />
            </View>
          </View>
        ) : null}

        {step === 'everything' ? (
          <View testID="clear-everything-step">
            <Text style={[z.title, { marginTop: 14 }]}>{t('clearData.everything.title')}</Text>
            <Text style={[z.sub, { marginTop: 8 }]}>{t('clearData.everything.text')}</Text>
            {anyLocked ? (
              <Text style={[z.sub, { marginTop: 8 }]} testID="clear-everything-keeps-locked">
                {t('clearData.everything.keepsLocked')}
              </Text>
            ) : null}
            {anyUnsent ? (
              <>
                <Warning text={`${t('clearData.everything.notSynced')} ${t('clearData.unsyncedWarning')}`} testID="clear-everything-warning" />
                <Text style={[z.sub, { marginTop: 10 }]}>{t('clearData.everything.typeToConfirm', { Word: TYPE_TO_CONFIRM })}</Text>
                <ZedTextInput
                  value={typed}
                  onChangeText={setTyped}
                  autoCapitalize="characters"
                  autoCorrect={false}
                  placeholder={TYPE_TO_CONFIRM}
                  placeholderTextColor={C.tMuted}
                  style={st.input}
                  accessibilityLabel={t('clearData.everything.typeToConfirm', { Word: TYPE_TO_CONFIRM })}
                  testID="clear-type"
                />
              </>
            ) : null}
            <View style={st.buttons}>
              <ZButton title={t('common.back')} variant="ghost" onPress={back} style={{ flex: 1 }} testID="clear-back" />
              <ZButton
                title={t('clearData.everything.remove')}
                variant="danger"
                disabled={busy || (anyUnsent && typed.trim().toUpperCase() !== TYPE_TO_CONFIRM)}
                onPress={clearEverything}
                style={{ flex: 1.4 }}
                testID="clear-everything-confirm"
              />
            </View>
          </View>
        ) : null}
      </Sheet>
    </Modal>
  );
}

function SectionRow({ t, s, on, onPress }: { t: T; s: ClearSection; on: boolean; onPress: () => void }) {
  const locked = !!s.locked;
  return (
    <Pressable
      style={[st.row, on && st.rowOn, locked && st.rowLocked]}
      onPress={locked ? undefined : onPress}
      disabled={locked}
      accessibilityRole="checkbox"
      accessibilityState={{ checked: on, disabled: locked }}
      accessibilityLabel={`${s.title}, ${s.detail}${s.unsent ? `, ${t('clearData.row.unsyncedSpoken')}` : ''}${locked && s.note ? `, ${s.note}` : ''}`}
      testID={`clear-row-${s.id}`}
    >
      <View style={[st.box, on && st.boxOn, locked && st.boxLocked]}>
        {on ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.4} /> : locked ? <ZIcon name="lock" size={12} color={C.tMuted} /> : null}
      </View>
      <View style={{ marginLeft: 12 }}>
        <ZIcon name={s.icon} size={18} color={on ? C.primary : C.tMuted} />
      </View>
      <View style={{ flex: 1, marginLeft: 12 }}>
        <Text style={st.rowTitle}>{s.title}</Text>
        <Text style={st.rowDetail} testID={`clear-detail-${s.id}`}>
          {s.detail}
        </Text>
        {s.note ? (
          <Text style={st.rowNote} testID={locked ? `clear-locked-${s.id}` : undefined}>
            {s.note}
          </Text>
        ) : null}
      </View>
      {s.unsent ? (
        <View style={{ marginLeft: 8 }}>
          <Badge label={t('clearData.unsyncedBadge')} tone="warning" small testID={`clear-unsent-${s.id}`} />
        </View>
      ) : null}
    </Pressable>
  );
}

function Warning({ text, testID }: { text: string; testID?: string }) {
  return (
    <View style={st.warning} testID={testID}>
      <ZIcon name="info" size={18} color={C.danger} />
      <Text style={st.warningText}>{text}</Text>
    </View>
  );
}

function Tick({ on, onPress, label, testID }: { on: boolean; onPress: () => void; label: string; testID?: string }) {
  return (
    <Pressable style={st.tick} onPress={onPress} accessibilityRole="checkbox" accessibilityState={{ checked: on }} accessibilityLabel={label} testID={testID}>
      <View style={[st.box, on && st.boxDanger]}>{on ? <ZIcon name="check" size={14} color={C.tInverse} strokeWidth={2.4} /> : null}</View>
      <Text style={[z.body, { flex: 1, marginLeft: 10 }]}>{label}</Text>
    </Pressable>
  );
}

const st = StyleSheet.create({
  overline: { fontSize: 11, fontWeight: '700', color: C.tSecondary, letterSpacing: 0.5 },
  close: { width: 34, height: 34, borderRadius: 17, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  counter: { fontSize: 11, fontWeight: '600', color: C.tMuted, letterSpacing: 0.4 },
  link: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    minHeight: 56,
    paddingHorizontal: 14,
    paddingVertical: 10,
    marginBottom: 6,
    borderRadius: 10,
    borderWidth: 1,
    borderColor: C.border,
    backgroundColor: C.surface,
  },
  rowOn: { backgroundColor: C.primaryBg, borderColor: C.primary, borderWidth: 1.4 },
  rowLocked: { backgroundColor: C.muted, opacity: 0.75 },
  boxLocked: { borderColor: C.border, backgroundColor: C.muted },
  box: { width: 20, height: 20, borderRadius: 5, borderWidth: 1.6, borderColor: C.tMuted, backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center' },
  boxOn: { backgroundColor: C.primary, borderColor: C.primary },
  boxDanger: { backgroundColor: C.danger, borderColor: C.danger },
  rowTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary },
  rowDetail: { fontSize: 11, color: C.tMuted, marginTop: 2 },
  rowNote: { fontSize: 11, color: C.tSecondary, marginTop: 2 },
  warning: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.dangerBg, borderRadius: 12, padding: 12, marginTop: 10 },
  warningText: { flex: 1, marginLeft: 10, fontSize: 12, color: C.danger },
  tick: { flexDirection: 'row', alignItems: 'center', marginTop: 12 },
  buttons: { flexDirection: 'row', gap: 10, marginTop: 16 },
  everything: { alignSelf: 'center', marginTop: 12, paddingVertical: 4 },
  everythingText: { fontSize: 12, fontWeight: '700', color: C.danger, textDecorationLine: 'underline' },
  input: { borderWidth: 1, borderColor: C.border, borderRadius: 10, paddingHorizontal: 12, paddingVertical: 8, marginTop: 6, fontSize: 15, color: C.tPrimary, letterSpacing: 2 },
});
