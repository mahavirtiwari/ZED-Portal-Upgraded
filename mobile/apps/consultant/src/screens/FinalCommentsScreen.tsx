import React, { useEffect, useRef } from 'react';
import { Image, StyleSheet, Text, View } from 'react-native';
import { isNetworkAvailable, isNetworkError, isSuccess, useNavigation, useRoute, useUi } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { basicInfoSubmitted, leaveOutPunches, needsBasicInfoFirst, saveCloseMeeting, sendPendingPunches, submitBasicInformation, submitEndAssessment } from '../flows/submissions';
import { formatDay, formatTime, openPairToday, timeOf } from '../attendance';
import { allowCloseMeetingSubmission, EVIDENCE_SITE_TOUR, isFourthMilestone, isLead, isSiteTourMilestone, type SubmitAssessmentRequest } from '../models';
import { siteTourAsked } from '../siteTour';
import { C, CharCounter, HeroHeader, Page, SectionLabel, z, ZIcon, ZScroll } from '../ui/zed';
import { showFailureWithRetry, shownError } from './common';
import { base64Uri, BulletComments, Footer, geoText, ParticipantRow, SubmitButton, useBulletComment } from './MeetingScreens';

/** The closing meeting's comments: 1000 characters as before. */
const COMMENT_MAX = 1000;

/** The end of FinalCommentsActivity and SubmitParametersActivity after SubmitEndAssessment answered "1". */
export function useSubmissionSuccess(message: string) {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  return async () => {
    // 2026-12-07 (the product owner: "If closing meeting done, you automatically take this as a punch out and open the pop-up
    // for selfie"): with today's punch pair open, the case stays on the phone and the punch out opens at once; that punch out
    // removes the case (AttendanceScreen). Back from it lands on the milestone page, where Attendance still punches out.
    // 2026-12-26: not for a punch in the milestone was closed without (nothing to punch out of on the server).
    const d = app.details;
    const open = d ? openPairToday(d.attendanceData) : null;
    if (d && !isFourthMilestone(d) && open && !open.inEntry?.leftOut) {
      d.isCloseMeetingSubmitted = true;
      d.milestoneEnded = true;
      await app.update();
      nav.reset([{ name: 'AssessmentOptions' }, { name: 'Attendance', params: { autoPunchOut: true } }]);
      return;
    }
    if (await app.deleteAssessorData()) {
      ui.alert(null, message, [{ text: t('common.ok'), onPress: () => nav.reset([{ name: 'Login' }]) }], false);
    } else {
      ui.toast(t('finalComments.removeLocalFailed'), { long: true });
    }
  };
}

/**
 * 2026-12-26 (as ZED SA): every punch before SubmitEndAssessment (the closing comments and Sync Data's closing row). True = go on with the
 * closing: all are sent, or the consultant chose to close without the refused ones. Shows and hides the loading itself.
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

/** FinalCommentsActivity: the closing meeting's (or the co-consultant's final) comments, then SubmitEndAssessment. */
export function FinalCommentsScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const { params } = useRoute<{ closeMeetingData?: SubmitAssessmentRequest; finalSubmission?: boolean }>();
  const request = params.closeMeetingData;
  // Comments as "• point" lines, 1000 characters in all as before.
  // 2026-12-30: a closing saved on the phone without its comments comes back here (Sync Data).
  const comments = useBulletComment(COMMENT_MAX, request?.endComment ?? '');
  const onSuccess = useSubmissionSuccess(t('finalComments.completed'));
  const punchesDone = usePunchesBeforeClosing();
  const d = app.details!;
  const busy = useRef(false);

  useEffect(() => {
    if (!request) {
      ui.toast(t('finalComments.dataMissing'));
      nav.pop();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  if (!request) return null;

  // This screen's showAlert goes back to the dashboard.
  const leave = (message: string) => ui.alert(null, message, [{ text: t('common.ok'), onPress: () => nav.reset([{ name: 'AssessmentOptions' }]) }], false);

  const submitData = async (): Promise<void> => {
    // 2026-12-18: photos kept on the phone do not hold up a milestone whose unit has no site tour (siteTourAsked).
    const tourWanted = !isSiteTourMilestone(d) || siteTourAsked(d);
    if (tourWanted && !d.isSiteTourSubmitted && (await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR)).length > 0) {
      return leave(t('finalComments.syncSiteTourFirst'));
    }
    const offline = async () => {
      if (await saveCloseMeeting(app, request)) leave(t('messages.savedLocally'));
      else ui.toast(t('finalComments.networkUnavailable'));
    };
    if (!(await isNetworkAvailable())) return offline();
    if (needsBasicInfoFirst(app) && d.saBasicInformation) {
      ui.showLoading();
      const r = await submitBasicInformation(app, d.saBasicInformation);
      ui.hideLoading();
      if (!isSuccess(r)) return showFailureWithRetry(ui, t, r.errorMessage, () => onSubmit(), 'messages.unknownError');
      await basicInfoSubmitted(app);
      return submitData();
    }
    // 2026-12-26: every punch first; a refused one is the consultant's choice.
    if (!(await punchesDone(t('finalComments.pleaseWait')))) return;
    let response = null;
    try {
      response = await submitEndAssessment(app, request, message => ui.toast(message, { long: true }));
    } catch (e) {
      ui.hideLoading();
      if (isNetworkError(e)) return offline();
      // 2026-12-04 (audit M6): an HTTP error (5xx) or unreadable answer says so, with Retry.
      return showFailureWithRetry(ui, t, shownError(e, t), () => onSubmit());
    }
    ui.hideLoading();
    const status = response ? String(response.status ?? '') : '';
    if (status === '1') {
      await onSuccess();
    } else if (status === '4') {
      if (await saveCloseMeeting(app, request)) {
        leave((response?.errorMessage ? response.errorMessage + '\n\n' : '') + t('finalComments.savedLocallyStatus4'));
      } else {
        ui.toast(t('finalComments.submitError'));
      }
    } else {
      // 2026-12-04 (audit M6): a refusal, or no answer at all (an evidence refused already said why), with Retry.
      if (response) showFailureWithRetry(ui, t, response.errorMessage, () => onSubmit());
    }
  };

  const onSubmit = async () => {
    // 2026-12-04 (audit H5): a second tap while the first is being handled does nothing.
    if (busy.current) return;
    busy.current = true;
    try {
      // A point still being typed is part of the comment.
      const comment = comments.final();
      if (comment == null) return;
      // 2026-12-30 (rule 54, the user: "Opening meeting and closing meeting [comments] should always be mandatory").
      if (!comment.trim()) return ui.toast(t(isLead(d) ? 'finalComments.commentMissing' : 'finalComments.commentMissingFinal'));
      request.userType = d.userType;
      request.endComment = comment;
      if (allowCloseMeetingSubmission(d)) {
        await submitData();
        return;
      }
      await saveCloseMeeting(app, request);
      leave(t('finalComments.savedLocallyPending'));
    } finally {
      busy.current = false;
    }
  };

  // What the closing meeting captured (none on the co-consultant's final submission).
  const participants = request.endParticipants ?? [];
  const meetingPhoto = (request.assessmentPhotos ?? []).find(p => !!p.photo && (p.name ?? '').includes('Closing Meeting Photo')) ?? null;
  const geo = geoText(request.latitude, request.longitude);

  return (
    <Page testID="final-comments">
      <HeroHeader title={params.finalSubmission ? t('finalComments.title.final') : t('finalComments.title.closing')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={z.screenPad} keyboardShouldPersistTaps="handled">
        {participants.length > 0 ? (
          <View>
            <SectionLabel label={t('finalComments.participants')} right={<Text style={z.muted}>{String(participants.length)}</Text>} style={{ marginTop: 0 }} />
            {participants.map((p, i) => (
              <ParticipantRow key={`${p.name}-${i}`} p={p} index={i} />
            ))}
          </View>
        ) : null}
        {meetingPhoto?.photo ? (
          <View style={styles.photoDone}>
            <ZIcon name="check" size={22} color={C.success} />
            <View style={{ flex: 1, marginLeft: 14 }}>
              <Text style={styles.photoDoneTitle}>{t('finalComments.photoCaptured')}</Text>
              <View style={[z.rowCenter, { marginTop: 3 }]}>
                <ZIcon name="map-pin" size={12} color={C.tMuted} />
                <Text style={[z.muted, { marginLeft: 4, flex: 1 }]}>{geo ? t('finalComments.geoTagged', { Location: geo }) : t('finalComments.geoTaggedAuto')}</Text>
              </View>
            </View>
            <Image source={{ uri: base64Uri(meetingPhoto.photo) }} style={styles.photoThumb} resizeMode="cover" />
          </View>
        ) : null}
        <View style={styles.labelRow}>
          <Text style={styles.label} testID="final-comments-label">
            {isLead(d) ? t('finalComments.label.summary') : t('finalComments.label.comments')}
          </Text>
          <CharCounter used={comments.used} limit={COMMENT_MAX} />
        </View>
        <BulletComments b={comments} placeholder={isLead(d) ? t('finalComments.placeholder.summary') : t('finalComments.placeholder.comments')} testID="final-comment" />
      </ZScroll>
      <Footer>
        <SubmitButton title={t('common.submit')} ready={!!(comments.comment.trim() || comments.point.trim())} onPress={onSubmit} testID="final-submit" />
      </Footer>
    </Page>
  );
}

const styles = StyleSheet.create({
  labelRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 8, marginBottom: 8 },
  label: { fontSize: 11, fontWeight: '600', color: C.tSecondary, letterSpacing: 0.5, textTransform: 'uppercase' },
  photoDone: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.primaryBg, borderRadius: 12, padding: 14, marginTop: 4, marginBottom: 12 },
  photoDoneTitle: { fontSize: 14, fontWeight: '600', color: C.tPrimary },
  photoThumb: { width: 40, height: 40, borderRadius: 8, marginLeft: 8 },
});
