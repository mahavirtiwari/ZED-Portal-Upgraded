import React, { useCallback, useMemo, useState } from 'react';
import { FlatList, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import {
  CheckBox,
  colors,
  dimens,
  Icon,
  isNetworkAvailable,
  isNetworkError,
  isSuccess,
  PhotosField,
  RadioButton,
  ScreenFrame,
  shapes,
  textStyles,
  UNKNOWN_ERROR,
  useFocusEffect,
  useNavigation,
  useRoute,
  useUi,
  ZedButton,
  ZedDialog,
  type BaseServiceResponse,
  htmlToPlain,
  useAppText,
} from '@zed/shared';
import { icons } from '../assets/icons';
import { useMsme } from '../app/context';
import { useOnline } from '../app/online';
import { AgencyPicker, usePlainText } from '../components/AgencyPicker';
import type { FacilitatorAgency } from '../api';
import { useScreenCapture } from '../components/capture';
import { RequirementVideoButton } from '../components/RequirementVideoButton';
import {
  certificationDetailsOf,
  evidenceRequirements,
  evidencesOf,
  Status,
  type CertificationType,
  type Evidence,
  type Requirement,
} from '../models';
import { queueEvidence } from '../sync/queue';
import { submitBasicInformation, submitEvidence } from '../sync/submissions';
import { clearSubmitted, isAlreadySubmitted } from '../sync/submitted';

const MAX_EVIDENCES = 5;

/** EvidencesActivity ("Documents Upload"). */
export function EvidencesScreen() {
  const app = useMsme();
  const nav = useNavigation();
  const ui = useUi();
  const online = useOnline();
  const type = useRoute<{ certificationType: CertificationType }>().params.certificationType;
  const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, type);
  const evidences = useMemo(() => evidencesOf(details), [details]);
  const requirementOf = useMemo(() => evidenceRequirements(details), [details]);
  const [selected, setSelected] = useState<Evidence | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const confirmText = useAppText('app.msme.evidences.finalSubmit.confirm');
  // "Were you assisted by a ZED Facilitator?". 2026-11-14 (approved): Yes = choose the assessment agency (searchable list
  // of those allowed for the level), to which the final submit allots the case; No keeps the automatic allotment.
  const [assisted, setAssisted] = useState<'yes' | 'no' | null>(null);
  const [agencies, setAgencies] = useState<FacilitatorAgency[] | null>(null);
  const [agencyId, setAgencyId] = useState<string | null>(null);
  const [agenciesLoading, setAgenciesLoading] = useState(false);
  const [agenciesError, setAgenciesError] = useState<string | null>(null);
  const canFinalSubmit = (confirmed || !confirmText) && (assisted === 'no' || (assisted === 'yes' && !!agencyId));
  const offlineAgencies = usePlainText('app.msme.evidences.agency.offline') || 'Please connect to the Internet to see the agencies.';
  const agenciesFailed = usePlainText('app.msme.evidences.agency.loadFailed') || 'The agencies could not be loaded.';
  const loadAgencies = async () => {
    if (!app.loginId) return;
    if (!(await isNetworkAvailable())) {
      setAgenciesError(offlineAgencies);
      return;
    }
    setAgenciesLoading(true);
    setAgenciesError(null);
    try {
      const r = await app.api.getFacilitatorAgencies(app.loginId, type);
      if (isSuccess(r)) setAgencies(r.agencies ?? []);
      else setAgenciesError(r.errorMessage?.trim() || agenciesFailed);
    } catch (e) {
      setAgenciesError(isNetworkError(e) ? offlineAgencies : agenciesFailed);
    } finally {
      setAgenciesLoading(false);
    }
  };
  const answer = (value: 'yes' | 'no') => {
    // A changed answer asks for the confirmation again.
    setConfirmed(false);
    setAssisted(value);
    if (value === 'yes' && agencies == null && !agenciesLoading) void loadAgencies();
  };
  const [, rerender] = useState(0);
  const refresh = () => rerender(x => x + 1);
  const facilitatorQuestion = useAppText('app.msme.evidences.facilitator.question');
  // 2026-12-20 (approved design): the question and the agency in one "Before you submit" card; every wording an Admin text.
  const cardTitle = usePlainText('app.msme.evidences.facilitator.title');
  const questionHelp = usePlainText('app.msme.evidences.facilitator.help');
  const yesLabel = usePlainText('app.msme.evidences.facilitator.yes') || 'Yes';
  const noLabel = usePlainText('app.msme.evidences.facilitator.no') || 'No';
  const autoAllotNote = usePlainText('app.msme.evidences.facilitator.autoAllotNote');

  // updateFinalSubmitState (also onResume)
  const finalSubmitVisible = evidences.every(e => e.available === false || e.status === Status.SUBMITTED);
  useFocusEffect(useCallback(() => refresh(), []));

  /** onSyncClick */
  const onSyncClick = async (evidence: Evidence) => {
    if (!app.loginId) return;
    const info = details?.basicInformation;
    if (info && info.status !== Status.SUBMITTED) {
      ui.showLoading();
      let r: BaseServiceResponse;
      try {
        r = await submitBasicInformation(app, type, info);
      } catch (e) {
        if (isNetworkError(e)) await queueEvidence(app, type, evidence.id, evidence.label ?? evidence.id);
        r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
      } finally {
        ui.hideLoading();
      }
      if (isSuccess(r)) {
        info.status = Status.SUBMITTED;
        await save(evidence);
        await app.persist();
      } else if (r.errorMessage) {
        ui.toast(r.errorMessage, { long: true });
        if (isAlreadySubmitted(r.errorMessage)) nav.reset([{ name: 'Dashboard' }]);
      }
      return;
    }
    ui.showLoading('Please wait, this may take a while...');
    let response: BaseServiceResponse | null;
    try {
      response = await submitEvidence(app, type, evidence);
    } catch (e) {
      // New: no answer from the server -> queued and sent when the connection returns.
      if (isNetworkError(e)) await queueEvidence(app, type, evidence.id, evidence.label ?? evidence.id);
      response = { status: '0', errorMessage: UNKNOWN_ERROR };
    } finally {
      ui.hideLoading();
    }
    await app.persist();
    if (isSuccess(response)) {
      evidence.status = Status.SUBMITTED;
      await app.queue.remove(`${app.loginId}:evidence:${type}:${evidence.id}`);
      ui.toast('Evidence submitted successfully', { long: true });
      await app.persist();
      refresh();
    } else {
      ui.showAlert(response?.errorMessage?.trim() ? response.errorMessage : UNKNOWN_ERROR);
      if (isAlreadySubmitted(response?.errorMessage)) nav.reset([{ name: 'Dashboard' }]);
    }
  };

  /** EvidenceFragmentCallback.save */
  const save = async (evidence: Evidence | null) => {
    refresh();
    await app.persist();
    if (evidence?.status === Status.COMPLETED) {
      if (await isNetworkAvailable()) await onSyncClick(evidence);
      else await queueEvidence(app, type, evidence.id, evidence.label ?? evidence.id); // new: sent when back online
    }
  };

  /**
   * ZED MSME: the facilitator question (above; Yes = SubmitFacilitatorDetails first) and the confirmation, then FinalSubmit.
   * The Bronze surveillance build's other questions (financial support availed, Silver upgrade, handholding;
   * SubmitFinancialAssistanceDetails) were the desktop assessor's, which the main system does not serve.
   */
  const finalSubmit = async () => {
    if (!app.loginId) return;
    ui.showLoading();
    let r: BaseServiceResponse;
    try {
      r = await app.api.finalSubmit(app.loginId, type, false, assisted === 'yes' ? agencyId : null);
    } catch (e) {
      r = { status: '0', errorMessage: e instanceof Error ? e.message : null };
    } finally {
      ui.hideLoading();
    }
    if (isSuccess(r)) {
      if (details) details.finalSubmitDone = true;
      await app.persist();
      await clearSubmitted(app);
      ui.toast('Submitted successfully', { long: true });
      nav.reset([{ name: 'Dashboard' }]);
    } else {
      ui.showAlert(r.errorMessage ?? UNKNOWN_ERROR);
    }
  };

  return (
    <ScreenFrame title="Documents Upload" offline={!online} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="evidences">
      <View style={{ flex: 1, padding: dimens.padding1 }}>
        <FlatList
          style={{ flex: 1 }}
          // New (2026-11-07): Basic Information can be changed until the final submit (the server accepts it again).
          ListHeaderComponent={
            details && !details.finalSubmitDone ? (
              <Pressable style={styles.editBasic} onPress={() => nav.push('BasicInformation', { certificationType: type, edit: true })} testID="edit-basic-info">
                <Text style={styles.editBasicText}>Need to change your Basic Information?</Text>
                <Text style={styles.editBasicLink}>EDIT</Text>
              </Pressable>
            ) : undefined
          }
          data={evidences}
          keyExtractor={(e, i) => `${e.id}-${i}`}
          renderItem={({ item, index }) => (
            <EvidenceRow
              evidence={item}
              requirement={requirementOf.get(item)}
              online={online}
              testID={`evidence-${index}`}
              onPress={() => {
                if (item.photos && item.photos.length > 0) item.status = Status.COMPLETED;
                setSelected(item);
                refresh();
              }}
              onLongPress={() => ui.alert('Info', item.iButton ?? '', [{ text: 'OK' }], false)}
              onUpload={() => onSyncClick(item)}
            />
          )}
        />
        {finalSubmitVisible ? (
          <ScrollView style={{ flexGrow: 0, maxHeight: '60%' }} keyboardShouldPersistTaps="handled">
            <View style={styles.card} testID="facilitator-question">
              {cardTitle ? <Text style={styles.cardTitle}>{cardTitle}</Text> : null}
              <Text style={styles.question}>{facilitatorQuestion ? htmlToPlain(facilitatorQuestion.html) : 'Were you assisted by a ZED Facilitator?'}</Text>
              {questionHelp ? <Text style={styles.questionHelp}>{questionHelp}</Text> : null}
              <View style={styles.choices} accessibilityRole="radiogroup">
                <Choice label={yesLabel} selected={assisted === 'yes'} onPress={() => answer('yes')} testID="facilitator-yes" />
                <Choice label={noLabel} selected={assisted === 'no'} onPress={() => answer('no')} testID="facilitator-no" />
              </View>
              {assisted === 'yes' ? (
                <>
                  <View style={styles.divider} />
                  <AgencyPicker
                    agencies={agencies}
                    selected={agencyId}
                    onSelect={setAgencyId}
                    loading={agenciesLoading}
                    error={agenciesError}
                    onRetry={() => void loadAgencies()}
                  />
                </>
              ) : null}
              {assisted === 'no' && autoAllotNote ? (
                <View style={styles.info} testID="facilitator-auto-note">
                  <View style={styles.infoIcon}>
                    <Text style={styles.infoIconText}>i</Text>
                  </View>
                  <Text style={styles.infoText}>{autoAllotNote}</Text>
                </View>
              ) : null}
            </View>
            {/* Switched off by the Admin (Admin → Texts): no confirmation to tick. */}
            {confirmText ? <CheckBox label={htmlToPlain(confirmText.html)} checked={confirmed} onChange={setConfirmed} testID="confirm" /> : null}
            <ZedButton title="Final Submit" disabled={!canFinalSubmit} onPress={finalSubmit} testID="final-submit" />
          </ScrollView>
        ) : null}
      </View>
      {selected ? (
        <EvidenceDialog
          evidence={selected}
          onClose={() => {
            setSelected(null);
            refresh();
          }}
          onDone={ev => {
            setSelected(null);
            save(ev);
          }}
        />
      ) : null}
    </ScreenFrame>
  );
}

/** A wide Yes / No answer of the facilitator question (2026-12-20 design): tinted with a tick when chosen. */
function Choice({ label, selected, onPress, testID }: { label: string; selected: boolean; onPress: () => void; testID: string }) {
  return (
    <Pressable
      onPress={onPress}
      style={[styles.choice, selected && styles.choiceOn]}
      accessibilityRole="radio"
      accessibilityState={{ selected, checked: selected }}
      accessibilityLabel={label}
      testID={testID}>
      {selected ? <Text style={[styles.choiceText, styles.choiceTextOn, styles.choiceTick]}>✓</Text> : null}
      <Text style={[styles.choiceText, selected && styles.choiceTextOn]}>{label}</Text>
    </Pressable>
  );
}

/** evidences_list_row via EvidenceListAdapter */
function EvidenceRow({
  evidence,
  requirement,
  online,
  onPress,
  onLongPress,
  onUpload,
  testID,
}: {
  evidence: Evidence;
  /** The requirement of the evidence: its Admin video (2026-11-08) is shown next to the evidence. */
  requirement?: Requirement;
  online: boolean;
  onPress: () => void;
  onLongPress: () => void;
  onUpload: () => void;
  testID?: string;
}) {
  const offlineNote = useAppText('app.msme.offline.evidenceNote');
  const startIcon = evidence.status === Status.COMPLETED ? icons.ic_complete : evidence.status === Status.SUBMITTED ? icons.ic_done : icons.ic_grey_tick;
  return (
    <Pressable style={styles.row} onPress={onPress} onLongPress={onLongPress} testID={testID}>
      <View style={styles.rowLabel}>
        <Icon icon={startIcon} />
        <Text style={[textStyles.defaultLabel, styles.rowText]} testID={testID ? `${testID}-label` : undefined}>
          {evidence.label}
        </Text>
        <RequirementVideoButton url={requirement?.videoUrl} code={requirement?.code} style={styles.rowVideo} />
        <Icon icon={icons.ic_evidence_open} />
      </View>
      {evidence.status === Status.COMPLETED ? (
        <View style={styles.note}>
          <Text style={styles.noteText}>
            {online ? 'Sync your offline changes now' : offlineNote ? htmlToPlain(offlineNote.html) : ''}
          </Text>
          {online ? (
            <Pressable style={styles.upload} onPress={onUpload} testID={testID ? `${testID}-upload` : undefined}>
              <Icon icon={icons.ic_upload} size={18} tint={colors.white} />
              <Text style={styles.uploadText}>UPLOAD</Text>
            </Pressable>
          ) : null}
        </View>
      ) : null}
    </Pressable>
  );
}

/** EvidenceFragment (not cancelable). */
function EvidenceDialog({ evidence, onClose, onDone }: { evidence: Evidence; onClose: () => void; onDone: (e: Evidence) => void }) {
  const app = useMsme();
  const ui = useUi();
  const capturer = useScreenCapture('snackbar');
  const [photos, setPhotos] = useState(evidence.photos ?? []);
  const showAvailability = evidence.validationRequired === true && (evidence.photos ?? []).length === 0;
  const [available, setAvailable] = useState<boolean | null>(() => {
    if (!showAvailability) {
      evidence.available = null;
      return null;
    }
    return evidence.available ?? null;
  });

  return (
    <ZedDialog visible title={evidence.label ?? ''} onClose={onClose} cancelable={false} testID="evidence-dialog">
      {showAvailability ? (
        <View style={[shapes.greyOutlineRectangle, styles.available]}>
          <Text style={[textStyles.defaultLabel, { fontWeight: 'normal', flex: 1 }]}>Certificate Available</Text>
          <RadioButton label="Yes" selected={available === true} onPress={() => (setAvailable(true), (evidence.available = true))} style={{ margin: dimens.padding1 }} testID="available-yes" />
          <RadioButton
            label="No"
            selected={available === false}
            testID="available-no"
            onPress={() => {
              if ((evidence.photos ?? []).length > 0) {
                ui.toast('There are photos already attached', { center: true });
                setAvailable(true);
                evidence.available = true;
                return;
              }
              setAvailable(false);
              evidence.available = false;
            }}
            style={{ margin: dimens.padding1 }}
          />
        </View>
      ) : null}
      {/* 2026-11-07: the photos are asked for after "Certificate Available: Yes" (none for No). */}
      {(showAvailability ? available === true : available !== false) ? (
        <PhotosField
          label="Attach photos (max. 5 photos)"
          photos={photos}
          maxPhotos={MAX_EVIDENCES}
          allowPick={evidence.validationRequired ?? false}
          onChange={list => {
            setPhotos(list);
            evidence.photos = list;
            app.persist();
          }}
          capturer={capturer}
          store={app.photos}
          testID="evidence-photos"
        />
      ) : null}
      <ZedButton
        title="Done"
        small
        testID="evidence-done"
        onPress={() => {
          if ((evidence.photos ?? []).length > 0) evidence.status = Status.COMPLETED;
          else if (evidence.available === false) evidence.status = Status.SUBMITTED;
          else evidence.status = Status.IN_PROGRESS;
          onDone(evidence);
        }}
      />
    </ZedDialog>
  );
}

const styles = StyleSheet.create({
  editBasic: {
    flexDirection: 'row',
    alignItems: 'center',
    margin: dimens.padding1,
    padding: dimens.padding3,
    borderRadius: 8,
    borderWidth: 1,
    borderColor: colors.appColor,
    backgroundColor: colors.appColor3,
  },
  editBasicText: { flex: 1, color: colors.black, fontSize: 14 },
  editBasicLink: { color: colors.appColorDark, fontWeight: 'bold', fontSize: 14, marginLeft: dimens.padding2 },
  row: { ...shapes.lightGreyOutlineFilled, margin: dimens.padding1, padding: 2 },
  rowLabel: { flexDirection: 'row', alignItems: 'center', padding: dimens.padding2 },
  rowText: { flex: 1, flexShrink: 1, marginHorizontal: dimens.padding1, marginBottom: 0 },
  rowVideo: { marginLeft: 0, marginRight: dimens.padding1 },
  note: { flexDirection: 'row', alignItems: 'center', backgroundColor: colors.yellow },
  noteText: { flex: 1, fontSize: dimens.textSize14, padding: dimens.padding2, color: colors.black },
  upload: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: colors.orange,
    borderRadius: 4,
    paddingHorizontal: 12,
    paddingVertical: 10,
    margin: dimens.padding2,
  },
  uploadText: { color: colors.white, fontWeight: 'bold', fontSize: 14, marginLeft: 6 },
  available: { flexDirection: 'row', alignItems: 'center', margin: dimens.padding1, paddingHorizontal: dimens.padding2 },
  // 2026-12-20 (approved design): the "Before you submit" card. A thin full border, never a coloured side/top stripe.
  card: { backgroundColor: colors.white, borderWidth: 1, borderColor: '#dde3e6', borderRadius: 12, margin: dimens.padding1, padding: 14 },
  cardTitle: { fontSize: 12, fontWeight: 'bold', letterSpacing: 0.6, textTransform: 'uppercase', color: '#1a7f78', marginBottom: 10 },
  question: { fontSize: 15, fontWeight: 'bold', color: colors.black, lineHeight: 20, marginBottom: 4 },
  questionHelp: { fontSize: 12, color: '#6b7680', lineHeight: 17, marginBottom: 10 },
  choices: { flexDirection: 'row', marginTop: 4, marginHorizontal: -6 },
  choice: {
    flex: 1,
    minHeight: 44,
    flexDirection: 'row',
    alignItems: 'center',
    justifyContent: 'center',
    paddingHorizontal: 8,
    borderWidth: 1.5,
    borderColor: '#dde3e6',
    borderRadius: 10,
    backgroundColor: colors.white,
    marginHorizontal: 6,
  },
  choiceOn: { backgroundColor: '#e1f2ef', borderColor: '#1a7f78' },
  choiceText: { fontSize: 14, fontWeight: '600', color: '#4a5560', textAlign: 'center', flexShrink: 1 },
  choiceTextOn: { color: '#135e58', fontWeight: 'bold' },
  choiceTick: { marginRight: 8 },
  divider: { height: 1, backgroundColor: '#e8ecee', marginVertical: 14, marginHorizontal: -14 },
  info: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    marginTop: 10,
    paddingHorizontal: 11,
    paddingVertical: 9,
    borderWidth: 1,
    borderColor: '#cfe2ef',
    borderRadius: 10,
    backgroundColor: '#eef6fb',
  },
  infoIcon: { width: 18, height: 18, borderRadius: 9, backgroundColor: '#1a6aa6', alignItems: 'center', justifyContent: 'center', marginRight: 8, marginTop: 1 },
  infoIconText: { color: colors.white, fontSize: 12, fontWeight: 'bold', fontStyle: 'normal' },
  infoText: { flex: 1, fontSize: 13, color: '#24506e', lineHeight: 18 },
});
