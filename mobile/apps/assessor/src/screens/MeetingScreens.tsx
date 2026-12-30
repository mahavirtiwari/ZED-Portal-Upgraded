import React, { useCallback, useMemo, useRef, useState, useSyncExternalStore } from 'react';
import { Image, Pressable, StyleSheet, Text, View, type StyleProp, type ViewStyle } from 'react-native';
import { formatDate, htmlToPlain, isNetworkAvailable, isNetworkError, isSuccess, useBrandTheme, useNavigation, useRoute, useUi, type Coordinates } from '@zed/shared';
import { PREFS } from '../db/stores';
import { useSa } from '../app/context';
import { randomUuid } from '../util/uuid';
import {
  draftSitePhotos,
  meetingDraft,
  newAssessmentRequest,
  openMeetingSubmitted,
  saveOpenMeetingOffline,
  setMeetingDraft,
} from '../flows/submissions';
import { useInlineCapture } from '../photo/capture';
import { FAILED_TO_SUBMIT, newPhotoInformation, SAVED_LOCALLY, type Participant, type PhotoInformation, type SubmitAssessmentRequest } from '../models';
import { C, Card, CharCounter, Field, HeroHeader, Page, Strip, z, ZButton, ZIcon, ZScroll, type IconName, useBottomInset } from '../ui/zed';

const COMMENT_MAX = 500;

/** A participant's name compared case- and spacing-blind (the assessor rows). */
export const nameKey = (name: string | null | undefined) => (name ?? '').trim().replace(/\s+/g, ' ').toUpperCase();

// ------------------------------------------------------------------ building blocks of the on-site screens (also used by Attendance and Final Comments)

/** The image of an inline (base64) photo. */
export const base64Uri = (base64: string) => `data:image/jpeg;base64,${base64.replace(/\s/g, '')}`;

/** "lat, long" of a geo-tag, or null without one. */
export function geoText(lat: string | number | null | undefined, long: string | number | null | undefined): string | null {
  return lat != null && long != null && lat !== '' && long !== '' ? `${lat}, ${long}` : null;
}

/**
 * The full-width bottom call to action. Not `ready` (something still missing) it looks disabled like the design's
 * empty state, but stays pressable so the screen's own checks still answer with their messages.
 */
export function SubmitButton({ title, ready, onPress, style, testID }: { title: string; ready: boolean; onPress: () => void; style?: StyleProp<ViewStyle>; testID?: string }) {
  // 2026-11-15: in the Admin's theme when ready (mid).
  const theme = useBrandTheme();
  return (
    <Pressable style={({ pressed }) => [styles.submit, theme && { backgroundColor: theme.mid }, !ready && styles.submitIdle, pressed && { opacity: 0.85 }, style]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <Text style={[styles.submitText, !ready && { color: C.tDisabled }]}>{title}</Text>
    </Pressable>
  );
}

/** Dashed "nothing captured yet" box of any size (dashed_placeholder). */
export function DashedBox({ label, icon = 'camera', onPress, style, testID }: { label?: string; icon?: IconName; onPress?: () => void; style?: StyleProp<ViewStyle>; testID?: string }) {
  return (
    <Pressable style={[styles.dashed, style]} onPress={onPress} disabled={!onPress} testID={testID}>
      <ZIcon name={icon} size={22} color={C.tMuted} />
      {label ? <Text style={[z.muted, { marginTop: 6, textAlign: 'center' }]}>{label}</Text> : null}
    </Pressable>
  );
}

/** The tinted time / place card of the punch-out popup (07b). */
export function TimePlaceCard({ time, place }: { time: string; place: string }) {
  const t = useMeetingTexts();
  return (
    <View style={styles.timePlace}>
      <View style={z.rowCenter}>
        <ZIcon name="calendar" size={18} color={C.primary} />
        <View style={{ marginLeft: 10, flex: 1 }}>
          <Text style={styles.smallCaps}>{t('time')}</Text>
          <Text style={styles.timeValue}>{time}</Text>
        </View>
      </View>
      <View style={styles.timePlaceDivider} />
      <View style={z.rowCenter}>
        <ZIcon name="map-pin" size={16} color={C.primary} />
        <Text style={[z.sub, { marginLeft: 8, flex: 1 }]}>
          {place}
        </Text>
      </View>
    </View>
  );
}

// ------------------------------------------------------------------ screens

/** "09:14 AM" of a photo's stamp ("Oct 24, 2026 9:14 AM"), else the stamp as it is. */
const shotTime = (stamp: string | null | undefined) => {
  const m = /(\d{1,2}):(\d{2})\s*([AP]M)\s*$/i.exec(stamp ?? '');
  return m ? `${m[1]!.padStart(2, '0')}:${m[2]} ${m[3]!.toUpperCase()}` : stamp ?? '';
};

/** 2026-12-02: the meeting screens' wording (Admin → Texts, "Assessor app", app.assessor.meeting.*). */
const MEETING_TEXTS = 'app.assessor.meeting.';
type MeetingT = (key: string, fields?: Record<string, string | number>) => string;

export function useMeetingTexts(): MeetingT {
  const app = useSa();
  const revision = useSyncExternalStore(
    l => app.texts.subscribe(l),
    () => app.texts.getRevision(),
  );
  return useCallback(
    (key: string, fields?: Record<string, string | number>) => {
      const r = app.texts.get(MEETING_TEXTS + key, fields);
      return r ? htmlToPlain(r.html).trim() : '';
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [app, revision],
  );
}

/** 2026-12-02: the meeting's time, taken when its screen is first opened for the case and kept (prefs) for reopening. */
export function meetingStartedAt(app: { prefs: { get: (n: string, k: string) => string | null; set: (n: string, k: string, v: string) => void }; saId: string; zedId: string }, close: boolean, now = new Date()): Date {
  const key = `meetingStart.${close ? 'close' : 'open'}.${app.saId}.${app.zedId}`;
  const kept = app.prefs.get(PREFS.meetingDraft, key);
  const t = kept ? Date.parse(kept) : NaN;
  if (!Number.isNaN(t)) return new Date(t);
  app.prefs.set(PREFS.meetingDraft, key, now.toISOString());
  return now;
}

/**
 * 24 Site Photos (SiteImagesCapturingActivity): the two site exterior photos (the legacy took an exterior and an interior one).
 * 2026-12-02 (07): its own step of the case screen; Submit keeps them in the opening meeting's draft, which the Opening Meeting
 * opens and sends with its request (the server contract as before). Opened again, it shows the photos kept.
 */
export function SiteImagesScreen() {
  const bottomInset = useBottomInset(); // 2026-12-04: clear of the phone's navigation bar.
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { capture } = useInlineCapture();
  const t = useMeetingTexts();
  const kept = useMemo(() => draftSitePhotos(app), [app]);
  const [exterior, setExterior] = useState<PhotoInformation>(() => kept[0] ?? newPhotoInformation(randomUuid));
  const [exterior2, setExterior2] = useState<PhotoInformation>(() => kept[1] ?? newPhotoInformation(randomUuid));
  const request = useMemo(() => {
    const d = meetingDraft(app);
    return d && d.saId === app.saId && d.zedId === app.zedId ? d : newAssessmentRequest(app);
  }, [app]);

  const take = async (which: 'exterior' | 'exterior-2') => {
    const shot = await capture({ real: 'exterior' });
    if (!shot) return;
    const update = (p: PhotoInformation): PhotoInformation => ({
      ...p,
      photo: shot.base64,
      timeStamp: shot.timeStamp,
      notConfirmedReal: shot.real === 'unsure' ? true : null,
      name: which === 'exterior' ? 'Site Exterior Photo 1' : 'Site Exterior Photo 2',
    });
    if (which === 'exterior') setExterior(update);
    else setExterior2(update);
    if (shot.real === 'unsure') ui.toast(t('site.notConfirmed'), { long: true });
  };

  // 2026-12-04 (the product owner): a captured photo can be removed (after asking) and captured again before Submit.
  const remove = (which: 'exterior' | 'exterior-2') =>
    ui.alert(
      null,
      t('removePhotoConfirm'),
      [
        { text: t('no'), style: 'cancel' },
        {
          text: t('yes'),
          onPress: () => {
            const clear = (p: PhotoInformation): PhotoInformation => ({ ...p, photo: null, timeStamp: null });
            if (which === 'exterior') setExterior(clear);
            else setExterior2(clear);
            ui.toast(t('photoRemoved'));
          },
        },
      ],
      true,
    );

  const proceed = () => {
    if (!exterior.photo || !exterior2.photo) return ui.toast(t('site.missing'));
    request.assessmentPhotos = [exterior, exterior2];
    setMeetingDraft(app, request);
    nav.pop();
  };

  const shots = [
    { key: 'exterior' as const, label: t('site.photo1'), caption: t('site.caption1'), photo: exterior },
    { key: 'exterior-2' as const, label: t('site.photo2'), caption: t('site.caption2'), photo: exterior2 },
  ];
  const done = shots.filter(s => s.photo.photo).length;
  // The first missing photo is the one to take next (the design's orange "Capture" tile).
  const next = shots.find(s => !s.photo.photo)?.key;

  return (
    <Page testID="site-images">
      <HeroHeader title={t('site.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <View style={styles.banner}>
          <ZIcon name="camera" size={22} color={C.primary} />
          <View style={{ flex: 1, marginLeft: 14 }}>
            <Text style={styles.bannerTitle}>{t('site.bannerTitle')}</Text>
            <Text style={z.sub}>{t('site.bannerText')}</Text>
            <View style={[z.rowCenter, { marginTop: 4 }]}>
              <ZIcon name="map-pin" size={11} color={C.primary} />
              <Text style={styles.bannerGeo}>{t('site.geoTagged')}</Text>
            </View>
          </View>
        </View>
        <View style={styles.tiles}>
          {shots.map(s =>
            s.photo.photo ? (
              <Pressable key={s.key} style={styles.tile} onPress={() => take(s.key)} testID={`site-${s.key}`}>
                <Image source={{ uri: base64Uri(s.photo.photo) }} style={StyleSheet.absoluteFill} resizeMode="cover" testID={`site-${s.key}-image`} />
                <View style={styles.tilePin}>
                  <ZIcon name="map-pin" size={14} color={C.tInverse} />
                </View>
                <Pressable
                  style={styles.tileRemove}
                  onPress={() => remove(s.key)}
                  hitSlop={8}
                  accessibilityRole="button"
                  accessibilityLabel={t('removePhoto')}
                  testID={`site-${s.key}-remove`}
                >
                  <ZIcon name="close" size={14} color={C.tInverse} />
                </Pressable>
                <View style={styles.tileBar}>
                  <Text style={styles.tileBarText}>{`${s.caption} · ${shotTime(s.photo.timeStamp)}`}</Text>
                </View>
              </Pressable>
            ) : s.key === next ? (
              <Pressable key={s.key} style={[styles.tile, styles.tileNext]} onPress={() => take(s.key)} testID={`site-${s.key}`}>
                <ZIcon name="camera" size={32} color={C.primary} />
                <Text style={styles.tileNextText}>{t('site.capture')}</Text>
              </Pressable>
            ) : (
              <DashedBox key={s.key} label={s.label} onPress={() => take(s.key)} style={[styles.tile, { backgroundColor: C.surface }]} testID={`site-${s.key}`} />
            ),
          )}
        </View>
        {done > 0 ? <Text style={styles.tileHint}>{t('tapToRetake')}</Text> : null}
        <Strip
          tone={done === 2 ? 'success' : 'warning'}
          icon={done === 2 ? 'check' : 'info'}
          title={t('site.count', { Done: done })}
          text={done === 2 ? t('site.ready') : t('site.hint')}
        />
        <SubmitButton title={t('site.submit')} ready={done === 2} onPress={proceed} style={{ marginTop: 8 }} testID="site-images-proceed" />
      </ZScroll>
    </Page>
  );
}

/** MeetingDataCollectionActivity: opening (submitted here) or closing (continues to the final comments) meeting. */
export function MeetingScreen() {
  const bottomInset = useBottomInset(); // 2026-12-04: clear of the phone's navigation bar.
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ isCloseMeeting?: boolean; fromSiteImages?: boolean }>();
  const isClose = params.isCloseMeeting === true;
  const t = useMeetingTexts();
  const title = isClose ? 'Closing Meeting Photo' : 'Opening Meeting Photo';
  const startedText = useMemo(() => formatDate(meetingStartedAt(app, isClose), 'dd MMM yyyy, hh:mm a'), [app, isClose]);
  const d = app.details!;
  const request = useRef<SubmitAssessmentRequest>((params.fromSiteImages ? meetingDraft(app) : null) ?? newAssessmentRequest(app)).current;
  const [photo, setPhoto] = useState<PhotoInformation>(() => newPhotoInformation(randomUuid));
  const [coords, setCoords] = useState<Coordinates | null>(null);
  // 2026-11-30 (the product owner): the assessors are always participants and cannot be deleted; the opening meeting needs a
  // participant from the unit and its remarks (SA/SubmitStartAssessment refuses it otherwise).
  const assessorRows = useMemo<Participant[]>(
    () =>
      (d.assessors ?? [])
        .filter(a => a && (a.assessorName ?? '').trim())
        .map(a => ({ name: a.assessorName, designation: a.userType === '1' ? t('leadAssessor') : t('assessor') })),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [d.assessors],
  );
  const assessorKeys = useMemo(() => new Set(assessorRows.map(a => nameKey(a.name))), [assessorRows]);
  const isAssessor = (p: Participant) => assessorKeys.has(nameKey(p.name));
  const [participants, setParticipants] = useState<Participant[]>(() => {
    if (!isClose || !d.openMeetingParticipants?.length) return assessorRows;
    const opening = d.openMeetingParticipants.map(p => ({ name: p.name, designation: p.designation }));
    // Closing: the opening meeting's people, with any assessor missing from it put back in front.
    return [...assessorRows.filter(a => !opening.some(p => nameKey(p.name) === nameKey(a.name))), ...opening];
  });
  const [comment, setComment] = useState('');
  const unitPresent = participants.some(p => !isAssessor(p));
  // showAlert of this screen also leaves it (for the offline message and a mocked location alike).
  const leave = (message: string) => ui.alert(null, message, [{ text: 'OK', onPress: () => nav.reset([{ name: 'AssessmentOptions' }]) }], false);
  const { capture } = useInlineCapture({ onConnectionFailure: leave });

  const takePhoto = async () => {
    const shot = await capture();
    if (!shot) return;
    setCoords(shot.coords);
    setPhoto(p => ({ ...p, photo: shot.base64, timeStamp: shot.timeStamp, name: title }));
  };

  const addParticipant = async () => {
    const result = await promptParticipant(ui, t);
    if (result) setParticipants(list => [...list, result]);
  };

  const deleteParticipant = (index: number) => {
    ui.alert(
      null,
      t('deleteConfirm'),
      [
        { text: t('no'), style: 'cancel' },
        {
          text: t('yes'),
          onPress: () => {
            setParticipants(list => list.filter((_, i) => i !== index));
            ui.toast(t('deleted'));
          },
        },
      ],
      true,
    );
  };

  /** validateAndPrepareRequest */
  const prepare = (): boolean => {
    if (!photo.photo) {
      ui.toast(isClose ? t('noClosePhoto') : t('noOpenPhoto'));
      return false;
    }
    // removeIfPhotoExists(name), then the new photo
    request.assessmentPhotos = (request.assessmentPhotos ?? []).filter(p => !(p.name ?? '').includes(photo.name ?? ''));
    request.assessmentPhotos.push(photo);
    if (!coords) {
      ui.toast(t('noGeotag'));
      return false;
    }
    request.latitude = coords.latitude;
    request.longitude = coords.longitude;
    for (const p of request.assessmentPhotos) {
      p.latitude = request.latitude;
      p.longitude = request.longitude;
    }
    if (participants.length === 0) {
      ui.toast(t('noParticipant'));
      return false;
    }
    if (!isClose && !comment.trim()) {
      ui.toast(t('noRemarks'));
      return false;
    }
    if (!isClose && !unitPresent) {
      ui.toast(t('noUnitParticipant'));
      return false;
    }
    if (isClose) {
      request.endParticipants = participants;
    } else {
      request.startParticipants = participants;
      request.inputComment = comment;
    }
    return true;
  };

  const submitOpenMeeting = async () => {
    const offline = async () => {
      if (await saveOpenMeetingOffline(app, request, participants)) leave(SAVED_LOCALLY);
      else ui.toast(t('noNetwork'));
    };
    if (!(await isNetworkAvailable())) return offline();
    ui.showLoading('Please Wait...');
    let response = null;
    try {
      response = await app.api.submitStartAssessment(request);
    } catch (e) {
      ui.hideLoading();
      // New: no answer from the server -> kept and sent when the connection returns.
      if (isNetworkError(e)) return offline();
      response = null;
    }
    ui.hideLoading();
    if (isSuccess(response)) {
      ui.toast(t('submitted'), { long: true });
      await openMeetingSubmitted(app, participants);
      nav.reset([{ name: 'AssessmentOptions' }]);
    } else {
      ui.toast(response?.errorMessage ? response.errorMessage : FAILED_TO_SUBMIT, { long: true });
    }
  };

  const onSubmit = () => {
    if (!prepare()) return;
    if (isClose) nav.push('FinalComments', { closeMeetingData: request });
    else submitOpenMeeting();
  };

  const captured = !!photo.photo;
  const full = participants.length >= 15;
  const geo = coords ? geoText(coords.latitude, coords.longitude) : null;
  const ready = captured && participants.length > 0 && (isClose || (unitPresent && !!comment.trim()));

  return (
    <Page testID="meeting">
      <HeroHeader title={isClose ? t('closeTitle') : t('openTitle')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} keyboardShouldPersistTaps="handled">
        {/* 2026-12-02: the time is taken when the meeting is first opened (kept for the case), not on a tap. */}
        <Card>
          <View style={z.rowCenter}>
            <ZIcon name="calendar" size={18} color={C.primaryText} />
            <View style={{ marginLeft: 10, flex: 1 }}>
              <Text style={styles.smallCaps}>{t('time')}</Text>
              <Text style={styles.timeValue} testID="meeting-time">
                {startedText}
              </Text>
            </View>
          </View>
          <View style={styles.cardDivider} />
          <Text style={[styles.meetingState, { color: C.success }]} testID="meeting-state">
            {isClose ? t('closeInProgress') : t('inProgress')}
          </Text>
        </Card>

        <Card testID="participants-card">
          <View style={styles.stepHead}>
            <Text style={styles.stepTitle}>
              {t('participants').toUpperCase()}
              <Text style={styles.star}> *</Text>
            </Text>
            <Text style={styles.stepRight} testID="participants-count">
              {t('added', { Count: participants.length })}
            </Text>
          </View>
          {participants.length === 0 ? (
            <Text style={[z.muted, { paddingVertical: 8 }]} testID="participants-empty">
              {t('noParticipants')}
            </Text>
          ) : (
            participants.map((p, i) => {
              const qci = isAssessor(p);
              return (
                <View key={`${p.name}-${i}`} style={[styles.participant, i < participants.length - 1 && styles.participantDivider]}>
                  <View style={styles.numberCircle}>
                    <Text style={styles.numberText} testID={`participant-${i}-number`}>
                      {String(i + 1)}
                    </Text>
                  </View>
                  <View style={{ flex: 1, marginLeft: 12 }}>
                    <Text style={styles.participantName} testID={`participant-${i}`}>
                      {p.name}
                    </Text>
                    <Text style={z.sub} testID={`participant-${i}-role`}>
                      {qci ? t('roleQci', { Role: p.designation ?? '' }) : t('roleUnit', { Role: p.designation ?? '' })}
                    </Text>
                  </View>
                  {qci ? null : (
                    <Pressable onPress={() => deleteParticipant(i)} hitSlop={8} style={styles.deleteTouch} accessibilityLabel="Delete participant" testID={`participant-${i}-delete`}>
                      <ZIcon name="close" size={16} color={C.danger} />
                    </Pressable>
                  )}
                </View>
              );
            })
          )}
          <Pressable
            style={({ pressed }) => [styles.addButton, full && styles.addButtonOff, pressed && { opacity: 0.85 }]}
            onPress={full ? undefined : addParticipant}
            disabled={full}
            accessibilityRole="button"
            testID="add-participant"
          >
            <ZIcon name="plus" size={16} color={C.tInverse} strokeWidth={2.4} />
            <Text style={styles.addButtonText}>{t('addParticipant')}</Text>
          </Pressable>
        </Card>

        <Card testID="photo-card">
          <View style={styles.stepHead}>
            <Text style={styles.stepTitle}>
              {t('photo').toUpperCase()}
              <Text style={styles.star}> *</Text>
            </Text>
            {captured ? (
              <View style={styles.capturedChip} testID="photo-captured">
                <ZIcon name="check" size={12} color={C.successText} strokeWidth={2.4} />
                <Text style={styles.capturedText}>{t('captured')}</Text>
              </View>
            ) : null}
          </View>
          {captured ? (
            <>
              <View style={styles.photoFrame}>
                <Image source={{ uri: base64Uri(photo.photo!) }} style={StyleSheet.absoluteFill} resizeMode="cover" testID="meeting-photo-image" />
                <View style={styles.photoChip} testID="lat-long">
                  <ZIcon name="map-pin" size={12} color={C.tInverse} />
                  <Text style={styles.photoChipText}>{[shotTime(photo.timeStamp), geo].filter(Boolean).join(' · ')}</Text>
                </View>
              </View>
              <ZButton title={t('retake')} variant="outline" icon="camera" onPress={takePhoto} style={{ marginTop: 12 }} testID="meeting-photo" />
            </>
          ) : (
            <View style={styles.photoBox}>
              <ZIcon name="camera" size={28} color={C.primaryText} />
              <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={takePhoto} accessibilityRole="button" testID="meeting-photo">
                <Text style={styles.captureButtonText}>{t('capture')}</Text>
              </Pressable>
              <View style={[z.rowCenter, { marginTop: 10 }]}>
                <ZIcon name="map-pin" size={12} color={C.tMuted} />
                <Text style={[z.muted, { marginLeft: 4 }]}>{t('geoTagged')}</Text>
              </View>
            </View>
          )}
        </Card>

        {!isClose ? (
          <Card testID="remarks-card">
            <View style={styles.stepHead}>
              <Text style={styles.stepTitle}>
                {t('remarks').toUpperCase()}
                <Text style={styles.star}> *</Text>
              </Text>
              <CharCounter used={comment.length} limit={COMMENT_MAX} />
            </View>
            <Field value={comment} onChangeText={setComment} multiline maxLength={COMMENT_MAX} autoCapitalize="sentences" placeholder={t('remarksPlaceholder')} style={{ marginBottom: 0 }} testID="meeting-comment" />
          </Card>
        ) : null}
        <SubmitButton title={isClose ? t('proceed') : t('submit')} ready={ready} onPress={onSubmit} style={{ marginTop: 8 }} testID="meeting-submit" />
      </ZScroll>
    </Page>
  );
}

/** showAddParticipantDialog: Name and Designation (cap words) with their errors. */
export function promptParticipant(ui: ReturnType<typeof useUi>, t: MeetingT): Promise<Participant | null> {
  return new Promise(resolve => {
    ui.custom(close => <ParticipantDialog t={t} onDone={p => (close(), resolve(p))} />, () => resolve(null));
  });
}

function ParticipantDialog({ t, onDone }: { t: MeetingT; onDone: (p: Participant | null) => void }) {
  const [name, setName] = useState('');
  const [designation, setDesignation] = useState('');
  const [error, setError] = useState<{ name?: string; designation?: string }>({});
  const add = () => {
    if (name.length <= 0) return setError({ name: t('noName') });
    if (designation.length <= 0) return setError({ designation: t('noDesignation') });
    onDone({ name, designation });
  };
  return (
    <View style={styles.dialog} testID="participant-dialog">
      <Text style={styles.dialogTitle}>{t('dialogTitle')}</Text>
      <Field label={t('name')} placeholder={t('name')} icon="user" value={name} onChangeText={setName} autoCapitalize="words" error={error.name} voice testID="participant-name" />
      <Field
        label={t('designation')}
        placeholder={t('designation')}
        icon="clipboard"
        value={designation}
        onChangeText={setDesignation}
        autoCapitalize="words"
        error={error.designation}
        voice
        testID="participant-designation"
      />
      <View style={styles.dialogButtons}>
        <ZButton title={t('cancel')} variant="ghost" onPress={() => onDone(null)} style={{ flex: 36 }} testID="participant-cancel" />
        <ZButton title={t('addParticipant')} onPress={add} style={{ flex: 64, marginLeft: 12 }} testID="participant-add" />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  submit: { minHeight: 52, borderRadius: 12, backgroundColor: C.primary, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 16 },
  submitIdle: { backgroundColor: C.muted },
  submitText: { fontSize: 15, fontWeight: '700', color: C.tInverse, letterSpacing: 0.3, textAlign: 'center' },
  dashed: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center', padding: 8 },
  smallCaps: { fontSize: 11, fontWeight: '600', color: C.tMuted, letterSpacing: 0.5 },
  timeValue: { fontSize: 14, fontWeight: '700', color: C.tPrimary, marginTop: 2 },
  timePlace: { backgroundColor: C.primaryBg, borderRadius: 12, padding: 12, marginBottom: 12 },
  timePlaceDivider: { height: 1, backgroundColor: C.divider, marginVertical: 10 },
  selfieCard: { flexDirection: 'row', borderColor: C.primary, borderWidth: 1, borderRadius: 12, padding: 12 },
  selfieSize: { width: 96, height: 116, borderRadius: 10 },
  selfiePhoto: { backgroundColor: C.tPrimary },
  selfieState: { fontSize: 13, fontWeight: '700', color: C.tPrimary, marginTop: 10 },
  pill: { marginTop: 10, height: 28, width: 96, borderRadius: 10, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  pillText: { fontSize: 11, fontWeight: '700', color: C.primaryDark },
  banner: { flexDirection: 'row', alignItems: 'flex-start', backgroundColor: C.primaryBg, borderRadius: 12, padding: 16, marginBottom: 16 },
  bannerTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary, marginBottom: 2 },
  bannerGeo: { fontSize: 11, fontWeight: '600', color: C.primary, marginLeft: 4 },
  tiles: { flexDirection: 'row', gap: 12, marginBottom: 16 },
  tile: { flex: 1, aspectRatio: 1 / 0.95, borderRadius: 14, overflow: 'hidden', alignItems: 'center', justifyContent: 'center', backgroundColor: C.primaryBg },
  tileNext: { backgroundColor: C.surface, borderColor: C.primary, borderWidth: 1 },
  tileNextText: { fontSize: 12, fontWeight: '700', color: C.primary, marginTop: 6 },
  tilePin: { position: 'absolute', top: 6, right: 6, width: 22, height: 22, borderRadius: 11, backgroundColor: C.primary, alignItems: 'center', justifyContent: 'center' },
  tileRemove: { position: 'absolute', top: 6, left: 6, width: 26, height: 26, borderRadius: 13, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center' },
  tileHint: { fontSize: 12, color: C.tSecondary, marginBottom: 10 },
  tileBar: { position: 'absolute', left: 0, right: 0, bottom: 0, height: 28, backgroundColor: C.primary, justifyContent: 'center', paddingHorizontal: 10 },
  tileBarText: { fontSize: 11, fontWeight: '600', color: C.tInverse },
  cardDivider: { height: 1, backgroundColor: C.divider, marginVertical: 10 },
  meetingState: { fontSize: 11, fontWeight: '600', textAlign: 'center' },
  stepHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 8, gap: 8 },
  stepTitle: { fontSize: 12, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.5, flexShrink: 1 },
  star: { color: C.danger },
  stepRight: { fontSize: 12, fontWeight: '700', color: C.primaryText },
  numberCircle: { width: 28, height: 28, borderRadius: 14, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  numberText: { fontSize: 13, fontWeight: '800', color: C.primaryText },
  addButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', minHeight: 44, borderRadius: 10, backgroundColor: C.primaryDark, marginTop: 12, gap: 6 },
  addButtonOff: { backgroundColor: C.muted },
  addButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  capturedChip: { flexDirection: 'row', alignItems: 'center', borderRadius: 11, backgroundColor: C.successBg, paddingHorizontal: 8, paddingVertical: 3, gap: 4 },
  capturedText: { fontSize: 11, fontWeight: '800', color: C.successText },
  photoBox: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', alignItems: 'center', justifyContent: 'center', paddingVertical: 20, paddingHorizontal: 12 },
  captureButton: { marginTop: 12, minWidth: 140, height: 40, paddingHorizontal: 24, borderRadius: 10, backgroundColor: C.primaryText, alignItems: 'center', justifyContent: 'center' },
  captureButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  photoFrame: { height: 180, borderRadius: 12, overflow: 'hidden', backgroundColor: C.muted },
  photoChip: { position: 'absolute', left: 8, bottom: 8, right: 8, flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', backgroundColor: 'rgba(15,23,42,0.72)', borderRadius: 10, paddingHorizontal: 8, paddingVertical: 4, gap: 4 },
  photoChipText: { flexShrink: 1, fontSize: 11, fontWeight: '700', color: C.tInverse },
  participant: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  participantDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  participantName: { fontSize: 13, fontWeight: '600', color: C.tPrimary },
  deleteTouch: { width: 28, height: 28, borderRadius: 8, alignItems: 'center', justifyContent: 'center' },
  dialog: { backgroundColor: C.surface, borderRadius: 16, padding: 18, margin: 20 },
  dialogTitle: { fontSize: 17, fontWeight: '700', color: C.tPrimary, marginBottom: 14 },
  dialogButtons: { flexDirection: 'row', marginTop: 4 },
});
