import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View, type StyleProp, type ViewStyle } from 'react-native';
import Svg, { Circle, Path } from 'react-native-svg';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { formatDate, isNetworkAvailable, isNetworkError, isSuccess, useBrandTheme, useNavigation, useRoute, useUi, VoiceInputButton, ZedTextInput, type Coordinates } from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { PREFS } from '../db/stores';
import {
  closeMeetingRequest,
  newAssessmentRequest,
  newPhoto,
  openMeetingRequest,
  openMeetingSubmitted,
  readMeetingDraft,
  saveMeetingDraft,
  saveOpenMeetingOffline,
  saveSitePhotos,
  submitOpenMeeting,
} from '../flows/submissions';
import { useInlineCapture } from '../photo/capture';
import {
  hasSitePhotos,
  requestPhoto,
  SITE_EXTERIOR_PHOTO,
  SITE_INTERIOR_PHOTO,
  type Participant,
  type PhotoInformation,
  type SubmitAssessmentRequest,
} from '../models';
import { C, Card, CharCounter, Field, HeroHeader, Page, Strip, useBottomInset, useKeyboardHeight, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';

const COMMENT_MAX = 500;
/** A participant's name and designation: the server's columns (MeetingParticipants, 500 characters). */
export const PARTICIPANT_MAX = 500;
/** A participant's name compared case- and spacing-blind (the team rows), as in ZED SA. */
export const nameKey = (name: string | null | undefined) => (name ?? '').trim().replace(/\s+/g, ' ').toUpperCase();

// ------------------------------------------------------------------ building blocks of the on-site screens (also used by Attendance, Training and Final Comments)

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

/** The white bar under the form that holds the bottom call to action. */
export function Footer({ children, testID }: { children: React.ReactNode; testID?: string }) {
  const insets = useSafeAreaInsets();
  // Above the keyboard there is no navigation bar to clear.
  const keyboard = useKeyboardHeight();
  return (
    <View style={[styles.footer, { paddingBottom: keyboard ? 12 : Math.max(insets.bottom, 12) }]} testID={testID}>
      {children}
    </View>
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

/** The outlined "Capture photograph" tile (capture_tile): camera, title and the geo-tag hint (null: none). */
export function CaptureTile({
  title,
  hint,
  onPress,
  style,
  testID,
}: {
  title?: string;
  hint?: string | null;
  onPress: () => void;
  style?: StyleProp<ViewStyle>;
  testID?: string;
}) {
  const t = useT();
  const shownHint = hint === undefined ? t('meeting.captureTile.hint') : hint;
  return (
    <Pressable style={({ pressed }) => [styles.captureTile, pressed && { opacity: 0.85 }, style]} onPress={onPress} accessibilityRole="button" testID={testID}>
      <ZIcon name="camera" size={28} color={C.primary} />
      <Text style={styles.captureTitle}>{title ?? t('meeting.captureTile.title')}</Text>
      {shownHint ? <Text style={[z.muted, { marginTop: 3, textAlign: 'center' }]}>{shownHint}</Text> : null}
    </Pressable>
  );
}

/** A captured photo (photo_tile): the image, the geo-tag pin (or another corner control) and the caption bar. */
export function ShotTile({
  uri,
  caption,
  onPress,
  corner,
  onRemove,
  removeLabel,
  style,
  testID,
}: {
  uri: string | null;
  caption: string;
  onPress?: () => void;
  corner?: React.ReactNode;
  /** 2026-12-04 (the user: "Remove option is not there. Make it like ZED SA"): the red × at the top left. */
  onRemove?: () => void;
  removeLabel?: string;
  style?: StyleProp<ViewStyle>;
  testID?: string;
}) {
  return (
    <Pressable style={[styles.shot, style]} onPress={onPress} disabled={!onPress} testID={testID}>
      {uri ? (
        <Image source={{ uri }} style={StyleSheet.absoluteFill} resizeMode="cover" testID={testID ? `${testID}-image` : undefined} />
      ) : (
        <ZIcon name="image" size={28} color={C.primary} />
      )}
      {corner ?? (
        <View style={styles.shotPin}>
          <ZIcon name="map-pin" size={14} color={C.tInverse} />
        </View>
      )}
      {onRemove ? (
        <Pressable
          style={styles.shotRemove}
          onPress={onRemove}
          hitSlop={8}
          accessibilityRole="button"
          accessibilityLabel={removeLabel}
          testID={testID ? `${testID}-remove` : undefined}
        >
          <ZIcon name="close" size={14} color={C.tInverse} />
        </Pressable>
      ) : null}
      <View style={styles.shotBar}>
        <Text style={styles.shotBarText}>{caption}</Text>
      </View>
    </Pressable>
  );
}

/** The tinted time / place card of the punch popups (03c / 03e). */
export function TimePlaceCard({ time, place }: { time: string; place: string }) {
  const t = useT();
  return (
    <View style={styles.timePlace}>
      <View style={z.rowCenter}>
        <ZIcon name="calendar" size={18} color={C.primaryDark} />
        <View style={{ marginLeft: 10, flex: 1 }}>
          <Text style={styles.smallCaps}>{t('meeting.timePlace.time')}</Text>
          <Text style={styles.timeValue}>{time}</Text>
        </View>
      </View>
      <View style={[z.rowCenter, { marginTop: 10 }]}>
        <ZIcon name="map-pin" size={16} color={C.primaryDark} />
        <Text style={[z.sub, { marginLeft: 10, flex: 1 }]}>{place}</Text>
      </View>
    </View>
  );
}

/** The selfie card of the punch popups (03c / 03f): preview, "Selfie required / captured", geo-tag, Capture / Retake. */
export function SelfieCard({ uri, geo, onPress, testID }: { uri: string | null; geo: string | null; onPress: () => void; testID?: string }) {
  const t = useT();
  return (
    <View style={[styles.selfieCard, !uri && styles.selfieCardEmpty]}>
      {uri ? (
        <Image source={{ uri }} style={[styles.selfieSize, styles.selfiePhoto]} resizeMode="cover" testID={testID ? `${testID}-image` : undefined} />
      ) : (
        <DashedBox onPress={onPress} style={styles.selfieSize} />
      )}
      <View style={{ flex: 1, marginLeft: 16 }}>
        {uri ? <ZIcon name="camera" size={22} color={C.primaryDark} /> : null}
        <Text style={[styles.selfieState, !uri && { marginTop: 0 }]}>{uri ? t('meeting.selfie.captured') : t('meeting.selfie.required')}</Text>
        {uri ? (
          <View style={[z.rowCenter, { marginTop: 6 }]}>
            <ZIcon name="map-pin" size={12} color={C.tMuted} />
            <Text style={[z.muted, { marginLeft: 4, flex: 1 }]}>{geo ? t('meeting.selfie.geoTaggedAt', { Location: geo }) : t('meeting.selfie.geoTagged')}</Text>
          </View>
        ) : (
          <Text style={[z.muted, { marginTop: 4 }]}>{t('meeting.selfie.requiredText')}</Text>
        )}
        {uri ? (
          <Pressable style={styles.pill} onPress={onPress} testID={testID}>
            <Text style={styles.pillText}>{t('meeting.selfie.retake')}</Text>
          </Pressable>
        ) : (
          <Pressable style={styles.pillFilled} onPress={onPress} testID={testID}>
            <ZIcon name="camera" size={15} color={C.tInverse} />
            <Text style={styles.pillFilledText}>{t('meeting.selfie.capture')}</Text>
          </Pressable>
        )}
      </View>
    </View>
  );
}

/** The design's trash icon (not in the kit). */
export function TrashIcon({ size = 18, color = C.danger }: { size?: number; color?: string }) {
  const sp = { fill: 'none', stroke: color, strokeWidth: 1.8, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const };
  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      <Path d="M3 6h18" {...sp} />
      <Path d="M8 6V4a1 1 0 0 1 1-1h6a1 1 0 0 1 1 1v2" {...sp} />
      <Path d="M5 6l1 14a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-14" {...sp} />
      <Path d="M10 11v6M14 11v6" {...sp} />
    </Svg>
  );
}

/** The design's clock icon (not in the kit). */
export function ClockIcon({ size = 18, color = C.primary }: { size?: number; color?: string }) {
  return (
    <Svg width={size} height={size} viewBox="0 0 24 24">
      <Circle cx={12} cy={12} r={9} fill="none" stroke={color} strokeWidth={1.8} />
      <Path d="M12 7v5l3 2" fill="none" stroke={color} strokeWidth={1.8} strokeLinecap="round" strokeLinejoin="round" />
    </Svg>
  );
}

/** A tinted round initial (participants). */
export function Initial({ name, size = 30 }: { name: string; size?: number }) {
  return (
    <View style={[styles.initial, { width: size, height: size, borderRadius: size / 2 }]}>
      <Text style={[styles.initialText, { fontSize: size * 0.42 }]}>{(name.trim()[0] ?? '?').toUpperCase()}</Text>
    </View>
  );
}

/** A participant card (name, designation) with an optional delete. */
export function ParticipantRow({ p, index, onDelete }: { p: Participant; index: number; onDelete?: () => void }) {
  const t = useT();
  return (
    <View style={styles.participant}>
      <Initial name={p.name ?? ''} />
      <View style={{ flex: 1, marginLeft: 12 }}>
        <Text style={styles.participantName} testID={onDelete ? `participant-${index}` : undefined}>
          {p.name}
        </Text>
        <Text style={z.sub}>{p.designation}</Text>
      </View>
      {onDelete ? (
        <Pressable onPress={onDelete} hitSlop={8} style={styles.deleteTouch} accessibilityLabel={t('participant.deleteLabel')} testID={`participant-${index}-delete`}>
          <TrashIcon />
        </Pressable>
      ) : null}
    </View>
  );
}

// ------------------------------------------------------------------ comments as bullet points

const BULLET = '• ';

/** The comment's points: one per line, without their bullet (a free-text comment of an older version gives one point per line). */
export const bulletsOf = (comment: string | null | undefined): string[] =>
  (comment ?? '')
    .split('\n')
    .map(l => l.replace(/^\s*[•\-*]\s*/, '').trim())
    .filter(l => l !== '');

/** The comment kept and sent: "• point" lines. */
export const bulletText = (points: readonly string[]) => points.map(p => BULLET + p.trim()).join('\n');

/**
 * A comment entered as points ("• point" lines). `limit` is the screen's character limit of the whole comment (the old
 * box's maxLength); none when the screen had none. `initial` is the comment saved before.
 */
export function useBulletComment(limit?: number, initial = '') {
  const ui = useUi();
  const tx = useT();
  const [comment, setComment] = useState(initial);
  const [point, setPoint] = useState('');
  const points = bulletsOf(comment);
  const withPoint = (t: string) => bulletText([...points, t]);
  const tooLong = (text: string) => {
    if (limit == null || text.length <= limit) return false;
    ui.toast(tx('meeting.comments.tooLong', { Limit: limit }));
    return true;
  };
  const add = () => {
    const t = point.trim();
    if (!t) return;
    const next = withPoint(t);
    if (tooLong(next)) return;
    setComment(next);
    setPoint('');
  };
  const remove = (i: number) => setComment(bulletText(points.filter((_, j) => j !== i)));
  /** The comment to save: a point still being typed is added to it; null (after the message) when it is too long. */
  const final = (): string | null => {
    const t = point.trim();
    if (!t) return comment;
    const next = withPoint(t);
    if (tooLong(next)) return null;
    setComment(next);
    setPoint('');
    return next;
  };
  const used = point.trim() ? withPoint(point.trim()).length : comment.length;
  // The characters left for the next point (its line break and bullet included), as the old box's maxLength.
  const room = limit == null ? undefined : Math.max(0, limit - (bulletText(points).length + (points.length ? 1 : 0) + BULLET.length));
  return { comment, setComment, point, setPoint, points, add, remove, final, used, room };
}

/** The points of a comment (one bullet each, removable) and the box to add the next one. */
export function BulletComments({ b, placeholder, error, testID }: { b: ReturnType<typeof useBulletComment>; placeholder: string; error?: string | null; testID: string }) {
  const tx = useT();
  return (
    <View style={{ marginBottom: 12 }}>
      <View style={[styles.bullets, error ? { borderColor: C.danger } : null]} testID={`${testID}-points`}>
        {b.points.map((t, i) => (
          <View key={`${i}-${t}`} style={styles.bulletRow} testID={`${testID}-point-${i}`}>
            <View style={styles.bulletDot} />
            <Text style={styles.bulletText}>{t}</Text>
            <Pressable onPress={() => b.remove(i)} hitSlop={8} testID={`${testID}-point-${i}-remove`} accessibilityLabel={tx('common.remove')}>
              <ZIcon name="close" size={14} color={C.tMuted} />
            </Pressable>
          </View>
        ))}
        <View style={[styles.bulletAdd, b.points.length === 0 && { marginTop: 0 }]}>
          <ZedTextInput
            value={b.point}
            onChangeText={b.setPoint}
            maxLength={b.room}
            placeholder={b.points.length ? tx('meeting.comments.addAnother') : placeholder}
            placeholderTextColor={C.tMuted}
            style={styles.bulletInput}
            multiline
            autoCapitalize="sentences"
            onSubmitEditing={b.add}
            blurOnSubmit
            returnKeyType="done"
            testID={testID}
          />
          <VoiceInputButton value={b.point} onChangeText={b.setPoint} maxLength={b.room} style={styles.bulletVoice} testID={testID} />
          <ZButton title={tx('meeting.comments.add')} small variant="outline" onPress={b.add} testID={`${testID}-add`} />
        </View>
      </View>
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

// ------------------------------------------------------------------ screens

/** SiteImagesCapturingActivity: the site exterior and interior photos, kept in the opening meeting row. */
export function SiteImagesScreen() {
  const app = useSa();
  const t = useT();
  const bottomInset = useBottomInset();
  const ui = useUi();
  const nav = useNavigation();
  const { capture } = useInlineCapture();
  const [request, setRequest] = useState<SubmitAssessmentRequest | null>(null);
  const [exterior, setExterior] = useState<PhotoInformation>(() => newPhoto());
  const [interior, setInterior] = useState<PhotoInformation>(() => newPhoto());

  useEffect(() => {
    // removePreference(ASSESSMENT_PREFS, ASSESSMENT_DATA)
    app.prefs.remove(PREFS.assessment, PREFS.assessmentData);
    openMeetingRequest(app)
      .then(r => {
        // 2026-12-04 (audit M1): a photo taken before a Back or a killed app (the draft) over the saved one.
        const kept = readMeetingDraft(app, 'open')?.sitePhotos ?? [];
        const ext = kept.find(p => p.name === SITE_EXTERIOR_PHOTO) ?? requestPhoto(r, SITE_EXTERIOR_PHOTO);
        const int = kept.find(p => p.name === SITE_INTERIOR_PHOTO) ?? requestPhoto(r, SITE_INTERIOR_PHOTO);
        if (ext) setExterior(ext);
        if (int) setInterior(int);
        setRequest(r);
      })
      // 2026-12-04 (audit L6): an unreadable saved row starts a new request instead of a page that never loads.
      .catch(() => setRequest(newAssessmentRequest(app)));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const take = async (which: 'exterior' | 'interior') => {
    // 2026-12-30: real pictures only; the exterior one may be kept at the third try, marked for the CO.
    const shot = await capture({ real: which === 'exterior' ? 'exterior' : true });
    if (!shot) return;
    // 2026-12-04 (audit H4): each photo keeps the geo-tag of its own capture.
    const update = (p: PhotoInformation): PhotoInformation => ({
      ...p,
      photo: shot.base64,
      timeStamp: shot.timeStamp,
      name: which === 'exterior' ? SITE_EXTERIOR_PHOTO : SITE_INTERIOR_PHOTO,
      notConfirmedReal: which === 'exterior' && shot.real === 'unsure' ? true : null,
      ...(shot.coords ? { latitude: shot.coords.latitude, longitude: shot.coords.longitude } : null),
    });
    if (which === 'exterior') setExterior(update);
    else setInterior(update);
    // 2026-12-04 (audit M1): kept at once (until Proceed puts it in the opening meeting's row).
    const next = update(which === 'exterior' ? exterior : interior);
    const other = which === 'exterior' ? interior : exterior;
    saveMeetingDraft(app, { draftOf: 'open', sitePhotos: [next, ...(other.photo ? [other] : [])] });
    if (next.notConfirmedReal) ui.toast(t('sitePhotos.notConfirmed'), { long: true });
  };

  // 2026-12-04 (the user: "Remove option is not there. Make it like ZED SA mobile app"): a captured photo can be removed
  // (after asking) and captured again; the draft keeps only the other photo.
  const remove = (which: 'exterior' | 'interior') =>
    ui.alert(
      null,
      t('sitePhotos.removeConfirm'),
      [
        { text: t('common.no'), style: 'cancel' },
        {
          text: t('common.yes'),
          onPress: () => {
            const clear = (p: PhotoInformation): PhotoInformation => ({ ...p, photo: null, timeStamp: null });
            if (which === 'exterior') setExterior(clear);
            else setInterior(clear);
            const other = which === 'exterior' ? interior : exterior;
            saveMeetingDraft(app, { draftOf: 'open', sitePhotos: other.photo ? [other] : [] });
            ui.toast(t('sitePhotos.removed'));
          },
        },
      ],
      true,
    );

  const proceed = async () => {
    if (!request) return;
    if (!exterior.photo) return ui.toast(t('sitePhotos.exteriorMissing'));
    if (!interior.photo) return ui.toast(t('sitePhotos.interiorMissing'));
    if (await saveSitePhotos(app, request, exterior, interior)) nav.pop();
    else ui.toast(t('sitePhotos.unknownError'));
  };

  const shots = [
    { key: 'exterior' as const, label: t('sitePhotos.exterior.label'), hint: t('sitePhotos.exterior.hint'), photo: exterior },
    { key: 'interior' as const, label: t('sitePhotos.interior.label'), hint: t('sitePhotos.interior.hint'), photo: interior },
  ];
  const done = shots.filter(s => s.photo.photo).length;

  return (
    <Page testID="site-images">
      <HeroHeader title={t('sitePhotos.title')} subtitle={app.zedId} onBack={() => nav.pop()} />
      {/* 2026-12-04: the Proceed button scrolls clear of the phone's navigation bar. */}
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]}>
        <View style={styles.banner}>
          <ZIcon name="camera" size={22} color={C.primaryDark} />
          <View style={{ flex: 1, marginLeft: 14 }}>
            <Text style={styles.bannerTitle}>{t('sitePhotos.banner.title')}</Text>
            <Text style={z.sub}>{t('sitePhotos.banner.text')}</Text>
            <View style={[z.rowCenter, { marginTop: 4 }]}>
              <ZIcon name="map-pin" size={11} color={C.primaryDark} />
              <Text style={styles.bannerGeo}>{t('sitePhotos.banner.geo')}</Text>
            </View>
          </View>
        </View>
        <View style={styles.tiles}>
          {shots.map(s =>
            s.photo.photo ? (
              <ShotTile
                key={s.key}
                uri={base64Uri(s.photo.photo)}
                caption={s.photo.timeStamp ? t('sitePhotos.caption', { Label: s.label, Time: s.photo.timeStamp }) : s.label}
                onPress={() => take(s.key)}
                onRemove={() => remove(s.key)}
                removeLabel={t('sitePhotos.removePhoto')}
                style={styles.tile}
                testID={`site-${s.key}`}
              />
            ) : (
              <CaptureTile key={s.key} title={t('sitePhotos.capture')} hint={`${s.label}\n${s.hint}`} onPress={() => take(s.key)} style={styles.tile} testID={`site-${s.key}`} />
            ),
          )}
        </View>
        {done > 0 ? <Text style={styles.tileHint}>{t('sitePhotos.tapToRetake')}</Text> : null}
        <Strip
          tone={done === 2 ? 'success' : 'warning'}
          icon={done === 2 ? 'check' : 'camera'}
          title={t('sitePhotos.strip.title', { Done: done })}
          text={done === 2 ? t('sitePhotos.strip.ready') : t('sitePhotos.strip.mandatory')}
        />
        <SubmitButton title={t('sitePhotos.proceed')} ready={done === 2} onPress={proceed} style={{ marginTop: 8 }} testID="site-images-proceed" />
      </ZScroll>
    </Page>
  );
}

/** MeetingDataCollectionActivity: opening (submitted here) or closing (continues to the final comments) meeting. */
export function MeetingScreen() {
  const bottomInset = useBottomInset(); // clear of the phone's navigation bar (the button is in the scroll, as in ZED SA).
  const app = useSa();
  const t = useT();
  const ui = useUi();
  const nav = useNavigation();
  const { params } = useRoute<{ isCloseMeeting?: boolean }>();
  const isClose = params.isCloseMeeting === true;
  // The photo's name kept with the request (data, not shown).
  const title = isClose ? 'Closing Meeting Photo' : 'Opening Meeting Photo';
  const d = app.details!;
  const kind = isClose ? 'close' : 'open';
  // The opening meeting row (site photos, and anything saved before), or a new request. 2026-12-04 (audit H4): the closing
  // meeting starts from a new request with its own data only, never from the opening meeting's row.
  const request = useRef<SubmitAssessmentRequest>(isClose ? closeMeetingRequest(app) : newAssessmentRequest(app));
  const currentRequest = () => request.current;
  // 2026-12-04 (audit M1): what was entered before Back or a killed app comes back.
  const [draft] = useState(() => readMeetingDraft(app, kind));
  const [shownPhoto, setShownPhoto] = useState<string | null>(() => draft?.photo?.photo ?? null);
  const [photo, setPhoto] = useState<PhotoInformation>(() => draft?.photo ?? newPhoto());
  const [coords, setCoords] = useState<Coordinates | null>(() => (draft?.latitude && draft.longitude ? { latitude: draft.latitude, longitude: draft.longitude } : null));
  // 2026-12-04 (the user: "Follow the same design and rule as per ZED SA mobile app"): the scheduled team is always among the
  // participants and cannot be deleted; the opening meeting also needs a participant from the unit and its remarks.
  const teamRows = useMemo<Participant[]>(
    () =>
      (d.assessors ?? [])
        .filter(a => a && (a.assessorName ?? '').trim())
        .map(a => ({ name: a.assessorName, designation: a.userType === '1' ? t('portfolio.role.lead') : t('meeting.participants.designation.consultant') })),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [d.assessors],
  );
  const teamKeys = useMemo(() => new Set(teamRows.map(a => nameKey(a.name))), [teamRows]);
  const isTeam = (p: Participant) => teamKeys.has(nameKey(p.name));
  const [participants, setParticipants] = useState<Participant[]>(() => {
    const kept = draft?.participants ?? (isClose && d.openMeetingParticipants?.length ? d.openMeetingParticipants.map(p => ({ name: p.name, designation: p.designation })) : []);
    // Any team member missing (an older draft, or the opening meeting's list) is put back in front.
    return [...teamRows.filter(a => !kept.some(p => nameKey(p.name) === nameKey(a.name))), ...kept];
  });
  const unitPresent = participants.some(p => !isTeam(p));
  // 2026-12-04: the meeting's time, taken when its screen is first opened for the case and kept with its draft (ZED SA).
  const [startedAt] = useState(() => {
    const kept = draft?.startedAt ? Date.parse(draft.startedAt) : NaN;
    if (!Number.isNaN(kept)) return new Date(kept);
    const now = new Date();
    saveMeetingDraft(app, { draftOf: kind, startedAt: now.toISOString() });
    return now;
  });
  // Comments as "• point" lines, 500 characters in all as before.
  const remarks = useBulletComment(COMMENT_MAX, draft?.inputComment ?? '');
  const busy = useRef(false);

  useEffect(() => {
    if (isClose) return;
    openMeetingRequest(app)
      .then(r => {
        request.current = r;
        // The saved photo of this meeting is shown (a new one is still needed to submit, as in the legacy screen).
        if (!draft?.photo?.photo) setShownPhoto(requestPhoto(r, title)?.photo ?? null);
        if (r.inputComment && !draft?.inputComment) remarks.setComment(r.inputComment);
      })
      // 2026-12-04 (audit L6): an unreadable saved row leaves the new request in place.
      .catch(() => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // 2026-12-04 (audit M1): the draft is kept half a second after each change.
  const first = useRef(true);
  useEffect(() => {
    if (first.current) {
      first.current = false;
      return;
    }
    const timer = setTimeout(
      () =>
        saveMeetingDraft(app, {
          draftOf: kind,
          participants,
          photo: photo.photo ? photo : null,
          latitude: coords?.latitude ?? null,
          longitude: coords?.longitude ?? null,
          inputComment: isClose ? null : remarks.comment,
        }),
      500,
    );
    return () => clearTimeout(timer);
  }, [app, kind, isClose, participants, photo, coords, remarks.comment]);
  // showAlert of this screen also leaves it (for the offline message and a mocked location alike).
  const leave = (message: string) => ui.alert(null, message, [{ text: t('common.ok'), onPress: () => nav.reset([{ name: 'AssessmentOptions' }]) }], false);
  const { capture } = useInlineCapture({ onConnectionFailure: leave });

  const takePhoto = async () => {
    const shot = await capture();
    if (!shot) return;
    setCoords(shot.coords);
    setPhoto(p => ({ ...p, photo: shot.base64, timeStamp: shot.timeStamp, name: title, latitude: shot.coords?.latitude ?? null, longitude: shot.coords?.longitude ?? null }));
    setShownPhoto(shot.base64);
  };

  const addParticipant = async () => {
    const result = await promptParticipant(ui);
    if (result) setParticipants(list => [...list, result]);
  };

  const deleteParticipant = (index: number) => {
    ui.alert(
      null,
      t('participant.deleteConfirm'),
      [
        { text: t('common.no'), style: 'cancel' },
        {
          text: t('common.yes'),
          onPress: () => {
            setParticipants(list => list.filter((_, i) => i !== index));
            ui.toast(t('participant.deleted'));
          },
        },
      ],
      true,
    );
  };

  /** validateAndPrepareRequest */
  const prepare = (comment: string): boolean => {
    const request = currentRequest();
    if (!photo.photo) {
      ui.toast(isClose ? t('meeting.photoMissing.close') : t('meeting.photoMissing.open'));
      return false;
    }
    if (!coords) {
      ui.toast(t('meeting.geotagMissing'));
      return false;
    }
    request.latitude = coords.latitude;
    request.longitude = coords.longitude;
    // removeIfPhotoExists(name), then the new photo with the geo-tag of its capture. 2026-12-04 (audit H4): the other photos
    // (the opening meeting's site photos) keep their own; only one saved without any takes the meeting's.
    request.assessmentPhotos = (request.assessmentPhotos ?? []).filter(p => !(p.name ?? '').includes(photo.name ?? ''));
    request.assessmentPhotos.push({ ...photo, latitude: photo.latitude || coords.latitude, longitude: photo.longitude || coords.longitude });
    for (const p of request.assessmentPhotos) {
      if (!p.latitude || !p.longitude) {
        p.latitude = coords.latitude;
        p.longitude = coords.longitude;
      }
    }
    if (participants.length === 0) {
      ui.toast(t('meeting.participantsMissing'));
      return false;
    }
    if (!isClose && !comment.trim()) {
      ui.toast(t('meeting.remarksMissing'));
      return false;
    }
    if (!isClose && !unitPresent) {
      ui.toast(t('meeting.unitParticipantMissing'));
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

  const submitOpen = async () => {
    const request = currentRequest();
    if (!hasSitePhotos(request)) return ui.toast(t('meeting.sitePhotosMissing'));
    await app.store.saveMeeting(app.userId, request, true);
    const offline = async () => {
      if (await saveOpenMeetingOffline(app, request, participants)) leave(t('meeting.savedLocally'));
      else ui.toast(t('meeting.networkUnavailable'));
    };
    if (!(await isNetworkAvailable())) return offline();
    ui.showLoading(t('meeting.pleaseWait'));
    let response = null;
    try {
      response = await submitOpenMeeting(app, request);
    } catch (e) {
      ui.hideLoading();
      // New: no answer from the server -> kept and sent when the connection returns.
      if (isNetworkError(e)) return offline();
      response = null;
    }
    ui.hideLoading();
    if (isSuccess(response)) {
      ui.toast(t('meeting.submitted'), { long: true });
      await openMeetingSubmitted(app, participants);
      nav.reset([{ name: 'AssessmentOptions' }]);
    } else {
      ui.toast(response?.errorMessage ? response.errorMessage : t('meeting.failed'), { long: true });
    }
  };

  const onSubmit = async () => {
    // 2026-12-04 (audit H5): a second tap while the first is being handled does nothing.
    if (busy.current) return;
    busy.current = true;
    try {
      // The opening meeting's remarks, with a point still being typed (the closing meeting has none here).
      const comment = isClose ? remarks.comment : remarks.final();
      if (comment == null) return;
      if (!prepare(comment)) return;
      if (isClose) nav.push('FinalComments', { closeMeetingData: currentRequest() });
      else await submitOpen();
    } finally {
      busy.current = false;
    }
  };

  const captured = !!photo.photo;
  const full = participants.length >= 15;
  const geo = coords ? geoText(coords.latitude, coords.longitude) : null;
  const ready = captured && participants.length > 0 && (isClose || (unitPresent && !!(remarks.comment.trim() || remarks.point.trim())));

  return (
    <Page testID="meeting">
      <HeroHeader title={isClose ? t('meeting.title.close') : t('meeting.title.open')} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={[z.screenPad, { paddingBottom: 32 + bottomInset }]} keyboardShouldPersistTaps="handled">
        <Card>
          <View style={z.rowCenter}>
            <ZIcon name="calendar" size={18} color={C.primaryDark} />
            <View style={{ marginLeft: 10, flex: 1 }}>
              <Text style={styles.smallCaps}>{t('meeting.time')}</Text>
              <Text style={styles.timeValue} testID="meeting-time">
                {formatDate(startedAt, 'dd MMM yyyy, hh:mm a')}
              </Text>
            </View>
          </View>
          <View style={styles.cardDivider} />
          <Text style={[styles.meetingState, { color: C.success }]} testID="meeting-state">
            {isClose ? t('meeting.closeInProgress') : t('meeting.inProgress')}
          </Text>
        </Card>

        <Card testID="participants-card">
          <View style={styles.stepHead}>
            <Text style={styles.stepTitle}>
              {t('meeting.participants.label').toUpperCase()}
              <Text style={styles.star}> *</Text>
            </Text>
            <Text style={styles.stepRight} testID="participants-count">
              {t('meeting.added', { Count: participants.length })}
            </Text>
          </View>
          {participants.length === 0 ? (
            <Text style={[z.muted, { paddingVertical: 8 }]} testID="participants-empty">
              {t('meeting.noParticipants')}
            </Text>
          ) : (
            participants.map((p, i) => {
              const team = isTeam(p);
              return (
                <View key={`${p.name}-${i}`} style={[styles.numbered, i < participants.length - 1 && styles.numberedDivider]}>
                  <View style={styles.numberCircle}>
                    <Text style={styles.numberText} testID={`participant-${i}-number`}>
                      {String(i + 1)}
                    </Text>
                  </View>
                  <View style={{ flex: 1, marginLeft: 12 }}>
                    <Text style={styles.numberedName} testID={`participant-${i}`}>
                      {p.name}
                    </Text>
                    <Text style={z.sub} testID={`participant-${i}-role`}>
                      {team ? t('meeting.roleTeam', { Role: p.designation ?? '' }) : t('meeting.roleUnit', { Role: p.designation ?? '' })}
                    </Text>
                  </View>
                  {team ? null : (
                    <Pressable onPress={() => deleteParticipant(i)} hitSlop={8} style={styles.deleteTouch} accessibilityLabel={t('participant.deleteLabel')} testID={`participant-${i}-delete`}>
                      <ZIcon name="close" size={16} color={C.danger} />
                    </Pressable>
                  )}
                </View>
              );
            })
          )}
          <Pressable
            style={({ pressed }) => [styles.addButton, full && styles.addButtonOff, pressed && !full && { opacity: 0.85 }]}
            onPress={full ? undefined : addParticipant}
            disabled={full}
            accessibilityRole="button"
            accessibilityState={{ disabled: full }}
            testID="add-participant"
          >
            <ZIcon name="plus" size={16} color={C.tInverse} strokeWidth={2.4} />
            <Text style={styles.addButtonText}>{t('meeting.participants.add')}</Text>
          </Pressable>
        </Card>

        <Card testID="photo-card">
          <View style={styles.stepHead}>
            <Text style={styles.stepTitle}>
              {t('meeting.photo.label').toUpperCase()}
              <Text style={styles.star}> *</Text>
            </Text>
            {captured ? (
              <View style={styles.capturedChip} testID="photo-captured">
                <ZIcon name="check" size={12} color={C.successText} strokeWidth={2.4} />
                <Text style={styles.capturedText}>{t('meeting.captured')}</Text>
              </View>
            ) : null}
          </View>
          {shownPhoto ? (
            <>
              <View style={styles.photoFrame}>
                <Image source={{ uri: base64Uri(shownPhoto) }} style={StyleSheet.absoluteFill} resizeMode="cover" testID="meeting-photo-image" />
                {captured ? (
                  <View style={styles.photoChip} testID="lat-long">
                    <ZIcon name="map-pin" size={12} color={C.tInverse} />
                    <Text style={styles.photoChipText}>{[photo.timeStamp, geo].filter(Boolean).join(' · ')}</Text>
                  </View>
                ) : null}
              </View>
              <ZButton title={t('meeting.retake')} variant="outline" icon="camera" onPress={takePhoto} style={{ marginTop: 12 }} testID="meeting-photo" />
            </>
          ) : (
            <View style={styles.photoBox}>
              <ZIcon name="camera" size={28} color={C.primaryDark} />
              <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={takePhoto} accessibilityRole="button" testID="meeting-photo">
                <Text style={styles.captureButtonText}>{t('meeting.capture')}</Text>
              </Pressable>
              <View style={[z.rowCenter, { marginTop: 10 }]}>
                <ZIcon name="map-pin" size={12} color={C.tMuted} />
                <Text style={[z.muted, { marginLeft: 4 }]}>{t('meeting.geoTagged')}</Text>
              </View>
            </View>
          )}
        </Card>

        {!isClose ? (
          <Card testID="remarks-card">
            <View style={styles.stepHead}>
              <Text style={styles.stepTitle}>
                {t('meeting.remarks.label').toUpperCase()}
                <Text style={styles.star}> *</Text>
              </Text>
              <CharCounter used={remarks.used} limit={COMMENT_MAX} />
            </View>
            <BulletComments b={remarks} placeholder={t('meeting.remarks.placeholder')} testID="meeting-comment" />
          </Card>
        ) : null}
        <SubmitButton title={isClose ? t('meeting.proceed') : t('common.submit')} ready={ready} onPress={onSubmit} style={{ marginTop: 8 }} testID="meeting-submit" />
      </ZScroll>
    </Page>
  );
}

/** showAddParticipantDialog: Name and Designation (cap words) with their errors. */
function promptParticipant(ui: ReturnType<typeof useUi>): Promise<Participant | null> {
  return new Promise(resolve => {
    ui.custom(close => <ParticipantDialog onDone={p => (close(), resolve(p))} />, () => resolve(null));
  });
}

function ParticipantDialog({ onDone }: { onDone: (p: Participant | null) => void }) {
  const insets = useSafeAreaInsets();
  const t = useT();
  const [name, setName] = useState('');
  const [designation, setDesignation] = useState('');
  const [error, setError] = useState<{ name?: string; designation?: string }>({});
  // 2026-12-04 (audit M5): trimmed, a blank entry refused; at most PARTICIPANT_MAX characters (the server's column).
  const add = () => {
    const n = name.trim();
    const des = designation.trim();
    if (n.length <= 0) return setError({ name: t('participant.nameMissing') });
    if (des.length <= 0) return setError({ designation: t('participant.designationMissing') });
    onDone({ name: n, designation: des });
  };
  return (
    <View style={styles.dialog} testID="participant-dialog">
      <View style={[z.rowBetween, styles.dialogHead]}>
        <Text style={styles.dialogTitle}>{t('participant.title')}</Text>
        <Pressable style={styles.close} onPress={() => onDone(null)} hitSlop={8} accessibilityLabel={t('common.close')} testID="participant-close">
          <ZIcon name="close" size={16} color={C.tSecondary} />
        </Pressable>
      </View>
      <Field
        label={t('participant.name.label')}
        placeholder={t('participant.name.placeholder')}
        icon="user"
        value={name}
        onChangeText={setName}
        maxLength={PARTICIPANT_MAX}
        autoCapitalize="words"
        error={error.name}
        voice
        testID="participant-name"
      />
      <Field
        label={t('participant.designation.label')}
        placeholder={t('participant.designation.placeholder')}
        icon="clipboard"
        value={designation}
        onChangeText={setDesignation}
        maxLength={PARTICIPANT_MAX}
        autoCapitalize="words"
        error={error.designation}
        voice
        testID="participant-designation"
      />
      <View style={styles.dialogButtons}>
        <ZButton title={t('common.cancel')} variant="ghost" onPress={() => onDone(null)} style={{ flex: 1 }} testID="participant-cancel" />
        <ZButton title={t('participant.add')} onPress={add} style={{ flex: 1, marginLeft: 12 }} testID="participant-add" />
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  submit: { minHeight: 52, borderRadius: 12, backgroundColor: C.primary, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 16 },
  submitIdle: { backgroundColor: C.muted },
  submitText: { fontSize: 15, fontWeight: '700', color: C.tInverse, letterSpacing: 0.3 },
  footer: { backgroundColor: C.surface, borderTopColor: C.border, borderTopWidth: 1, paddingHorizontal: 16, paddingTop: 12 },
  dashed: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center', padding: 8 },
  captureTile: { borderRadius: 14, borderWidth: 1.5, borderColor: C.primary, backgroundColor: C.surface, alignItems: 'center', justifyContent: 'center', padding: 12 },
  captureTitle: { fontSize: 13, fontWeight: '700', color: C.primaryDark, marginTop: 8, textAlign: 'center' },
  shot: { borderRadius: 14, overflow: 'hidden', alignItems: 'center', justifyContent: 'center', backgroundColor: C.primaryBg },
  shotPin: { position: 'absolute', top: 8, right: 8, width: 26, height: 26, borderRadius: 13, backgroundColor: C.primaryDark, alignItems: 'center', justifyContent: 'center' },
  shotRemove: { position: 'absolute', top: 8, left: 8, width: 26, height: 26, borderRadius: 13, backgroundColor: C.danger, alignItems: 'center', justifyContent: 'center' },
  shotBar: { position: 'absolute', left: 0, right: 0, bottom: 0, minHeight: 30, backgroundColor: C.primaryDark, justifyContent: 'center', paddingHorizontal: 12, paddingVertical: 6 },
  shotBarText: { fontSize: 11, fontWeight: '700', color: C.tInverse },
  smallCaps: { fontSize: 11, fontWeight: '700', color: C.tSecondary, letterSpacing: 0.5 },
  timeValue: { fontSize: 14, fontWeight: '700', color: C.tPrimary, marginTop: 2 },
  timePlace: { backgroundColor: C.primaryBg, borderRadius: 12, padding: 14, marginBottom: 12 },
  selfieCard: { flexDirection: 'row', alignItems: 'center', borderColor: C.primary, borderWidth: 1.5, borderRadius: 12, padding: 14 },
  selfieCardEmpty: { borderColor: C.border, backgroundColor: C.bg },
  selfieSize: { width: 84, height: 84, borderRadius: 10 },
  selfiePhoto: { backgroundColor: C.tPrimary },
  selfieState: { fontSize: 14, fontWeight: '700', color: C.tPrimary, marginTop: 8 },
  pill: { marginTop: 10, height: 30, width: 110, borderRadius: 8, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  pillText: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  pillFilled: { marginTop: 10, height: 32, paddingHorizontal: 12, alignSelf: 'flex-start', borderRadius: 8, backgroundColor: C.primary, flexDirection: 'row', alignItems: 'center' },
  pillFilledText: { fontSize: 12, fontWeight: '700', color: C.tInverse, marginLeft: 6 },
  initial: { backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  initialText: { fontWeight: '700', color: C.primaryDark },
  participant: { flexDirection: 'row', alignItems: 'center', backgroundColor: C.surface, borderColor: C.border, borderWidth: 1, borderRadius: 12, paddingHorizontal: 14, paddingVertical: 10, marginBottom: 8 },
  participantName: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  deleteTouch: { width: 32, height: 32, borderRadius: 8, alignItems: 'center', justifyContent: 'center' },
  bullets: { backgroundColor: C.surface, borderColor: C.border, borderWidth: 1, borderRadius: 12, padding: 12 },
  bulletRow: { flexDirection: 'row', alignItems: 'flex-start', paddingVertical: 5, gap: 8 },
  bulletDot: { width: 6, height: 6, borderRadius: 3, backgroundColor: C.primary, marginTop: 7 },
  bulletText: { flex: 1, fontSize: 14, color: C.tPrimary },
  bulletVoice: { alignSelf: 'center', padding: 0 },
  bulletAdd: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 6 },
  bulletInput: { flex: 1, minHeight: 40, borderColor: C.border, borderWidth: 1, borderRadius: 8, paddingHorizontal: 10, paddingVertical: 8, fontSize: 14, color: C.tPrimary },
  error: { color: C.danger, fontSize: 12, marginTop: 4 },
  banner: { flexDirection: 'row', alignItems: 'flex-start', backgroundColor: C.primaryBg, borderRadius: 12, padding: 16, marginBottom: 16 },
  bannerTitle: { fontSize: 13, fontWeight: '700', color: C.tPrimary, marginBottom: 2 },
  bannerGeo: { fontSize: 11, fontWeight: '600', color: C.primaryDark, marginLeft: 4 },
  // 2026-12-04 (the user: "Please see the alignment"): both tiles the same size, captured or not (a fixed share of the
  // row, not flex, so the capture tile's text never widens it).
  tiles: { flexDirection: 'row', justifyContent: 'space-between', marginBottom: 16 },
  tile: { width: '48%', aspectRatio: 1 / 1.2 },
  tileHint: { fontSize: 12, color: C.tSecondary, marginTop: -6, marginBottom: 10 },
  addRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', height: 48, borderRadius: 12, backgroundColor: C.primaryBg, borderColor: C.border, borderWidth: 1, marginBottom: 8 },
  addRowOff: { backgroundColor: C.muted },
  addRowText: { fontSize: 14, fontWeight: '700', color: C.primaryDark, marginLeft: 8 },
  // 2026-12-04: the meeting screen as in ZED SA.
  cardDivider: { height: 1, backgroundColor: C.divider, marginVertical: 10 },
  meetingState: { fontSize: 11, fontWeight: '600', textAlign: 'center' },
  stepHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 8, gap: 8 },
  stepTitle: { fontSize: 12, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.5, flexShrink: 1 },
  star: { color: C.danger },
  stepRight: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  numbered: { flexDirection: 'row', alignItems: 'center', paddingVertical: 8 },
  numberedDivider: { borderBottomColor: C.divider, borderBottomWidth: 1 },
  numberedName: { fontSize: 13, fontWeight: '600', color: C.tPrimary },
  numberCircle: { width: 28, height: 28, borderRadius: 14, backgroundColor: C.primaryBg, alignItems: 'center', justifyContent: 'center' },
  numberText: { fontSize: 13, fontWeight: '800', color: C.primaryDark },
  addButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', minHeight: 44, borderRadius: 10, backgroundColor: C.primaryDark, marginTop: 12, gap: 6 },
  addButtonOff: { backgroundColor: C.muted },
  addButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse },
  capturedChip: { flexDirection: 'row', alignItems: 'center', borderRadius: 11, backgroundColor: C.successBg, paddingHorizontal: 8, paddingVertical: 3, gap: 4 },
  capturedText: { fontSize: 11, fontWeight: '800', color: C.successText },
  photoBox: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', alignItems: 'center', justifyContent: 'center', paddingVertical: 20, paddingHorizontal: 12 },
  captureButton: { marginTop: 12, minWidth: 140, minHeight: 40, paddingHorizontal: 24, borderRadius: 10, backgroundColor: C.primaryDark, alignItems: 'center', justifyContent: 'center' },
  captureButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse, textAlign: 'center' },
  photoFrame: { height: 180, borderRadius: 12, overflow: 'hidden', backgroundColor: C.muted },
  photoChip: { position: 'absolute', left: 8, bottom: 8, right: 8, flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', backgroundColor: 'rgba(15,23,42,0.72)', borderRadius: 10, paddingHorizontal: 8, paddingVertical: 4, gap: 4 },
  photoChipText: { flexShrink: 1, fontSize: 11, fontWeight: '700', color: C.tInverse },
  // 2026-12-04: in the middle of the screen, as in ZED SA.
  dialog: { backgroundColor: C.surface, borderRadius: 16, padding: 18, margin: 20 },
  dialogHead: { paddingBottom: 12, marginBottom: 14, borderBottomColor: C.divider, borderBottomWidth: 1 },
  dialogTitle: { fontSize: 19, fontWeight: '700', color: C.tPrimary },
  close: { width: 32, height: 32, borderRadius: 16, backgroundColor: C.muted, alignItems: 'center', justifyContent: 'center' },
  dialogButtons: { flexDirection: 'row', marginTop: 4, paddingTop: 14, borderTopColor: C.divider, borderTopWidth: 1 },
});
