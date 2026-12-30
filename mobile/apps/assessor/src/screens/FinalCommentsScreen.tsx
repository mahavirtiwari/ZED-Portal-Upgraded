import React, { useEffect, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isNetworkError, isSuccess, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { formatDay, formatTime, isLatestEntryLogout, timeOf } from '../attendance';
import { useT } from '../content/texts';
import { basicInfoSubmitted, leaveOutPunches, needsBasicInfoFirst, saveCloseMeeting, sendPendingPunches, submitBasicInformation, submitEndAssessment } from '../flows/submissions';
import { areAllParametersSubmitted, type SubmitAssessmentRequest } from '../models';
import { Avatar, C, Card, CharCounter, Field, HeroHeader, Page, SectionLabel, useBottomInset, z, ZIcon, ZScroll } from '../ui/zed';
import { base64Uri, geoText, SubmitButton } from './MeetingScreens';

const COMMENT_MAX = 1000;

/** The end of FinalCommentsActivity and SubmitParametersActivity after SubmitEndAssessment answered "1". */
export function useSubmissionSuccess() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  return async () => {
    if (await app.deleteAssessorData()) {
      ui.alert(null, t('finalComments.completed'), [{ text: t('common.ok'), onPress: () => nav.reset([{ name: 'Login' }]) }], false);
    } else {
      ui.toast(t('finalComments.removeFailed'), { long: true });
    }
  };
}

/**
 * 2026-12-25: every punch before SubmitEndAssessment (Final comments and Sync Assessment's closing row). True = go on with the
 * closing: all are sent, or the assessor chose to close without the refused ones. Shows and hides the loading itself.
 */
export function usePunchesBeforeClosing() {
  const app = useSa();
  const ui = useUi();
  const t = useT();
  return async (loading: string): Promise<boolean> => {
    ui.showLoading(loading);
    const { blocked, refused } = await sendPendingPunches(app);
    if (!blocked && refused.length === 0) return true;
    ui.hideLoading();
    if (blocked) {
      ui.showAlert(blocked);
      return false;
    }
    const lines = refused.map(({ punch, reason }) =>
      t('finalComments.punchRefused.line', {
        Punch: t(punch.attendanceType === 'LOGIN' ? 'attendance.punchIn' : 'attendance.punchOut'),
        Time: `${formatDay(timeOf(punch))} ${formatTime(timeOf(punch))}`,
        Reason: reason,
      }),
    );
    const one = refused.length === 1;
    const text = t(one ? 'finalComments.punchRefused.text.one' : 'finalComments.punchRefused.text.other');
    const without = await new Promise<boolean>(resolve =>
      ui.alert(
        t('finalComments.punchRefused.title'),
        `${lines.join('\n')}\n\n${text}`,
        [
          { text: t('finalComments.punchRefused.back'), style: 'cancel', onPress: () => resolve(false) },
          { text: t(one ? 'finalComments.punchRefused.close.one' : 'finalComments.punchRefused.close.other'), onPress: () => resolve(true) },
        ],
        false,
      ),
    );
    if (!without) return false;
    ui.showLoading(loading);
    await leaveOutPunches(app, refused);
    return true;
  };
}

/** FinalCommentsActivity: the closing meeting's (or the assessor's final) comments, then SubmitEndAssessment. */
export function FinalCommentsScreen() {
  // 2026-12-04: the last item scrolls clear of the phone's navigation bar.
  const bottomInset = useBottomInset();
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ closeMeetingData?: SubmitAssessmentRequest; finalSubmission?: boolean }>();
  const request = params.closeMeetingData;
  // 2026-12-30: a closing saved on the phone without its comments comes back here (Sync Assessment).
  const [comment, setComment] = useState(request?.endComment ?? '');
  const [ticked, setTicked] = useState<string[]>([]);
  const onSuccess = useSubmissionSuccess();
  const punchesDone = usePunchesBeforeClosing();
  const t = useT();
  const d = app.details!;
  // V4 (2026-11-17, approved): the Admin's final submit checklist; every item must be ticked before Submit.
  const checklist = d.submitChecklist ?? [];
  const allTicked = checklist.every(i => ticked.includes(i.id));
  const toggle = (id: string) => setTicked(prev => (prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]));

  useEffect(() => {
    if (!request) {
      ui.toast(t('finalComments.dataMissing'));
      nav.pop();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  if (!request) return null;

  // This screen's showAlert goes back to the assessment options.
  const leave = (message: string) => ui.alert(null, message, [{ text: t('common.ok'), onPress: () => nav.reset([{ name: 'AssessmentOptions' }]) }], false);

  const submitData = async (): Promise<void> => {
    const offline = async () => {
      if (await saveCloseMeeting(app, request)) leave(t('messages.savedLocally'));
      else ui.toast(t('finalComments.networkUnavailable'));
    };
    if (!(await isNetworkAvailable())) return offline();
    if (needsBasicInfoFirst(app) && d.saBasicInformation) {
      ui.showLoading();
      const r = await submitBasicInformation(app, d.saBasicInformation);
      ui.hideLoading();
      if (!isSuccess(r)) return ui.toast(r.errorMessage ?? t('messages.unknownError'));
      await basicInfoSubmitted(app);
      return submitData();
    }
    if (!isLatestEntryLogout(d.attendanceData!)) {
      ui.alert(
        null,
        t('finalComments.punchOutFirst'),
        [
          {
            text: t('common.ok'),
            onPress: () =>
              nav.push('Attendance', {
                onResult: (ok: boolean) => ok && isLatestEntryLogout(app.details!.attendanceData!) && submitData(),
              }),
          },
        ],
        false,
      );
      return;
    }
    // 2026-12-25: every punch first; a refused one is the assessor's choice.
    if (!(await punchesDone(t('finalComments.submitting')))) return;
    let response = null;
    try {
      response = await submitEndAssessment(app, request);
    } catch (e) {
      ui.hideLoading();
      if (isNetworkError(e)) return offline();
    }
    ui.hideLoading();
    const status = response ? String(response.status ?? '') : '';
    if (status === '1') {
      await onSuccess();
    } else if (status === '4') {
      if (await saveCloseMeeting(app, request)) {
        leave((response?.errorMessage ? response.errorMessage + '\n\n' : '') + t('finalComments.savedLocally'));
      } else {
        ui.toast(t('finalComments.submitError'));
      }
    } else {
      ui.toast(response?.errorMessage ? response.errorMessage : t('messages.failedToSubmit'), { long: true });
    }
  };

  const onSubmit = async () => {
    // 2026-12-30 (rule 54, the user: "Opening meeting and closing meeting [comments] should always be mandatory").
    if (!comment.trim()) return ui.toast(t(d.userType === 2 ? 'finalComments.commentMissingFinal' : 'finalComments.commentMissing'));
    if (!allTicked) return ui.toast(t('finalComments.tickAll'));
    request.userType = d.userType;
    request.endComment = comment;
    // Kept with the closing data, so a submission saved on the phone sends the ticks when it syncs.
    if (d.submitChecklist) request.submitChecklist = checklist.map(i => i.id);
    if (!areAllParametersSubmitted(d)) {
      await saveCloseMeeting(app, request);
      leave(t('finalComments.parametersPending'));
      return;
    }
    await submitData();
  };

  // What the closing meeting captured (none on the assessor's final submission).
  const participants = request.endParticipants ?? [];
  const meetingPhoto = (request.assessmentPhotos ?? []).find(p => !!p.photo && (p.name ?? '').includes('Closing Meeting Photo')) ?? null;
  const geo = geoText(request.latitude, request.longitude);
  const summaryLabel = d.userType === 1 ? t('finalComments.summaryLabel') : t('finalComments.commentsLabel');

  return (
    <Page testID="final-comments">
      <HeroHeader title={params.finalSubmission ? t('finalComments.titleFinal') : t('finalComments.titleClosing')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} keyboardShouldPersistTaps="handled">
        {participants.length > 0 ? (
          <View>
            <SectionLabel label={t('finalComments.participants')} right={<Text style={z.muted}>{String(participants.length)}</Text>} />
            <Card style={styles.participantsCard}>
              {participants.map((p, i) => (
                <View key={`${p.name}-${i}`} style={[styles.participant, i < participants.length - 1 && styles.participantDivider]}>
                  <Avatar name={p.name ?? ''} size={28} />
                  <View style={{ flex: 1, marginLeft: 12 }}>
                    <Text style={styles.participantName}>{p.name}</Text>
                    <Text style={z.sub}>{p.designation}</Text>
                  </View>
                </View>
              ))}
            </Card>
          </View>
        ) : null}
        {meetingPhoto?.photo ? (
          <View style={styles.photoDone}>
            <ZIcon name="check" size={22} color={C.success} />
            <View style={{ flex: 1, marginLeft: 14 }}>
              <Text style={styles.photoDoneTitle}>{t('finalComments.photoCaptured')}</Text>
              <View style={[z.rowCenter, { marginTop: 3 }]}>
                <ZIcon name="map-pin" size={12} color={C.tMuted} />
                <Text style={[z.muted, { marginLeft: 4, flex: 1 }]}>
                  {geo ? t('finalComments.geoTagged', { Location: geo }) : t('finalComments.geoTaggedAuto')}
                </Text>
              </View>
            </View>
            <Image source={{ uri: base64Uri(meetingPhoto.photo) }} style={styles.photoThumb} resizeMode="cover" />
          </View>
        ) : null}
        <View style={styles.labelRow}>
          <Text style={styles.label} testID="final-comments-label">
            {summaryLabel}
          </Text>
          <CharCounter used={comment.length} limit={COMMENT_MAX} />
        </View>
        {/* The legacy layout's counter said 500 although the screen allowed 1000 characters; the counter shows 1000. */}
        <Field
          value={comment}
          onChangeText={setComment}
          multiline
          maxLength={COMMENT_MAX}
          autoCapitalize="sentences"
          placeholder={d.userType === 1 ? t('finalComments.summaryPlaceholder') : t('finalComments.commentsPlaceholder')}
          testID="final-comment"
        />
        {checklist.length > 0 ? (
          <View testID="submit-checklist">
            <SectionLabel label={t('finalComments.checklist')} right={<Text style={z.muted}>{t('finalComments.checklistCount', { Ticked: checklist.filter(i => ticked.includes(i.id)).length, Total: checklist.length })}</Text>} />
            <Card style={styles.checklistCard}>
              {checklist.map((item, i) => {
                const on = ticked.includes(item.id);
                return (
                  <Pressable
                    key={item.id}
                    onPress={() => toggle(item.id)}
                    style={[styles.checkRow, i < checklist.length - 1 && styles.participantDivider]}
                    accessibilityRole="checkbox"
                    accessibilityState={{ checked: on }}
                    testID={`check-${item.id}`}
                  >
                    <View style={[styles.checkBox, on && styles.checkBoxOn]}>{on ? <ZIcon name="check" size={14} color="#fff" /> : null}</View>
                    <Text style={styles.checkText}>{item.text}</Text>
                  </Pressable>
                );
              })}
            </Card>
          </View>
        ) : null}
        <SubmitButton title={t('common.submit')} ready={allTicked && !!comment.trim()} onPress={onSubmit} style={{ marginTop: 8 }} testID="final-submit" />
      </ZScroll>
    </Page>
  );
}

const styles = StyleSheet.create({
  labelRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 8, marginBottom: 8 },
  label: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.5, textTransform: 'uppercase' },
  participantsCard: { paddingVertical: 6 },
  participant: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  participantDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  participantName: { fontSize: 13, fontWeight: '600', color: C.tPrimary },
  photoDone: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.primaryBg, borderRadius: 12, padding: 14, marginBottom: 12 },
  photoDoneTitle: { fontSize: 14, fontWeight: '600', color: C.tPrimary },
  photoThumb: { width: 40, height: 40, borderRadius: 8, marginLeft: 8 },
  checklistCard: { paddingVertical: 4, marginBottom: 8 },
  checkRow: { flexDirection: 'row', alignItems: 'flex-start', paddingVertical: 10 },
  checkBox: { width: 20, height: 20, borderRadius: 5, borderWidth: 1.5, borderColor: C.tMuted, alignItems: 'center', justifyContent: 'center', marginRight: 12, marginTop: 1 },
  checkBoxOn: { backgroundColor: C.success, borderColor: C.success },
  checkText: { flex: 1, fontSize: 13, color: C.tPrimary, lineHeight: 19 },
});
