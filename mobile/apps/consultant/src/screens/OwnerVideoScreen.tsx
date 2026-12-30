import React, { useEffect, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  ensureCameraPermission,
  fileUri,
  phoneClockProblem,
  removePhoto,
  useNavigation,
  useUi,
  viewPhoto,
  zedDevice,
  type NativeVideo,
} from '@zed/shared';
import { useSa } from '../app/context';
import { useT, type T } from '../content/texts';
import { clockText, useSaPhotoCapture } from '../photo/capture';
import {
  OWNER_VIDEO_MAX_BYTES,
  OWNER_VIDEO_MAX_SECONDS,
  Status,
  type ConsultantPhoto,
  type OwnerVideo,
} from '../models';
import {
  C,
  Field,
  HeroHeader,
  Page,
  SectionLabel,
  SubmitButton,
  z,
  ZButton,
  ZIcon,
  ZScroll,
  type IconName,
} from '../ui/zed';
import { Footer } from './MeetingScreens';

/** The design's "THE OWNER SHOULD COVER" points (Admin texts). */
const OWNER_POINT_KEYS = [
  'ownerVideo.point.unitAndOwner',
  'ownerVideo.point.experience',
  'ownerVideo.point.improvements',
  'ownerVideo.point.benefits',
] as const;

/** A little slack over the minute: the camera stops at the limit, a frame or two may run over. */
const MAX_MS = OWNER_VIDEO_MAX_SECONDS * 1000 + 999;
const MONTHS = [
  'Jan',
  'Feb',
  'Mar',
  'Apr',
  'May',
  'Jun',
  'Jul',
  'Aug',
  'Sep',
  'Oct',
  'Nov',
  'Dec',
];

/** "00:58" */
export const clock = (ms: number) => {
  const s = Math.max(0, Math.round(ms / 1000));
  return `${String(Math.floor(s / 60)).padStart(2, '0')}:${String(
    s % 60,
  ).padStart(2, '0')}`;
};
/** "22 May 2026" */
const day = (iso: string | null | undefined) => {
  const t = iso ? new Date(iso) : null;
  return t && !Number.isNaN(t.getTime())
    ? `${t.getDate()} ${MONTHS[t.getMonth()]} ${t.getFullYear()}`
    : '';
};

/** What still keeps the Owner Video Byte from being attached, or null. */
export function ownerVideoMissing(v: OwnerVideo, t: T): string | null {
  if (!v.videoPath) return t('ownerVideo.missing.video');
  if ((v.covered ?? []).length < OWNER_POINT_KEYS.length)
    return t('ownerVideo.missing.points');
  if (!v.photo) return t('ownerVideo.missing.photo');
  if (!v.name?.trim()) return t('ownerVideo.missing.name');
  if (!v.designation?.trim()) return t('ownerVideo.missing.designation');
  return null;
}

/**
 * 2026-12-01 (the approved designs 08 / 08a / 11a / 11b, "Owner Video Byte"): milestone 3, lead only. The unit owner's video
 * (at most 1 minute: recorded with the camera, which stops by itself at the minute, or chosen from the gallery), the points
 * the owner should cover, one geo-tagged photograph of the owner, the owner's name and designation. "Attach to Milestone 3"
 * keeps it for Sync Data, which uploads it; until synced it can be retaken.
 */
export function OwnerVideoScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const d = app.details!;
  const capturer = useSaPhotoCapture();
  const [v, setV] = useState<OwnerVideo>(() => ({
    status: Status.TO_START,
    covered: [],
    ...(d.ownerVideo ?? {}),
  }));
  const unit = d.companyProfile?.msmeName ?? app.zedId;

  /** The latest state (a change builds on it, not on the render's copy: audit L3). */
  const latest = useRef(v);
  const typing = useRef<ReturnType<typeof setTimeout> | null>(null);
  const persist = async (kept: OwnerVideo) => {
    d.ownerVideo = kept;
    await app.update();
  };
  /**
   * Every change is kept on the phone; a change after attaching needs attaching again. 2026-12-04 (audit L3): typing in
   * the name or designation is kept half a second after the last key (and when the screen closes), not on every key.
   */
  const save = async (
    next: OwnerVideo | ((before: OwnerVideo) => OwnerVideo),
    debounce = false,
  ) => {
    const base = typeof next === 'function' ? next(latest.current) : next;
    const kept: OwnerVideo = {
      ...base,
      status:
        base.status === Status.COMPLETED
          ? Status.COMPLETED
          : Status.IN_PROGRESS,
    };
    latest.current = kept;
    setV(kept);
    if (typing.current) clearTimeout(typing.current);
    typing.current = null;
    if (debounce) {
      typing.current = setTimeout(() => {
        typing.current = null;
        persist(latest.current).catch(() => undefined);
      }, 500);
      return;
    }
    await persist(kept);
  };
  const change = (patch: Partial<OwnerVideo>, debounce = false) =>
    save(before => ({ ...before, ...patch, status: Status.IN_PROGRESS }), debounce);
  useEffect(
    () => () => {
      if (!typing.current) return;
      clearTimeout(typing.current);
      typing.current = null;
      persist(latest.current).catch(() => undefined);
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );

  /** A recorded or chosen video replaces the one before (its file goes). */
  const takeVideo = async (video: NativeVideo | null) => {
    if (!video) return;
    const refuse = (message: string) => {
      zedDevice().deleteFile(video.path);
      ui.showAlert(message);
    };
    const wrongTime = phoneClockProblem();
    if (wrongTime) return refuse(clockText(t, wrongTime));
    if (video.mimeType && !/mp4/i.test(video.mimeType))
      return refuse(t('ownerVideo.notMp4'));
    // 2026-12-04 (audit L3): a length that could not be read (0) is no proof of "at most a minute".
    if (!(video.durationMs > 0)) return refuse(t('ownerVideo.noDuration'));
    if (video.durationMs > MAX_MS) return refuse(t('ownerVideo.tooLong'));
    if (video.size > OWNER_VIDEO_MAX_BYTES)
      return refuse(t('ownerVideo.tooLarge'));
    const before = latest.current.videoPath;
    if (before && before !== video.path) zedDevice().deleteFile(before);
    await change({
      videoId: app.saId + Date.now(),
      videoPath: video.path,
      durationMs: video.durationMs,
      size: video.size,
      thumbnail: video.thumbnail || null,
      recordedAt: new Date().toISOString(),
    });
  };

  const pointsTicked = () =>
    (latest.current.covered ?? []).length >= OWNER_POINT_KEYS.length;

  /** 2026-12-30: no video while the phone's time can be wrong, as for a picture. */
  const clockRefused = (): boolean => {
    const wrongTime = phoneClockProblem();
    if (wrongTime) ui.showAlert(clockText(t, wrongTime));
    return !!wrongTime;
  };

  const record = async () => {
    if (!pointsTicked()) return ui.showAlert(t('ownerVideo.tickPointsFirst'));
    if (clockRefused()) return;
    if (!(await ensureCameraPermission()))
      return ui.showAlert(t('ownerVideo.cameraPermission'));
    try {
      await takeVideo(await zedDevice().captureVideo(OWNER_VIDEO_MAX_SECONDS));
    } catch {
      ui.toast(t('ownerVideo.recordFailed'));
    }
  };

  /**
   * 2026-12-04 (audit L3): the gallery needs the points ticked too, and a wait shows while the chosen video is copied (the
   * phone's picker gives no size before the copy, so the size is checked after it).
   */
  const choose = async () => {
    if (!pointsTicked()) return ui.showAlert(t('ownerVideo.tickPointsFirst'));
    if (clockRefused()) return;
    let video: NativeVideo | null = null;
    try {
      const picking = zedDevice().pickVideo();
      ui.showLoading(t('ownerVideo.copying'));
      video = await picking;
    } catch {
      return ui.toast(t('ownerVideo.openFailed'));
    } finally {
      ui.hideLoading();
    }
    await takeVideo(video);
  };

  const retake = async () => {
    if (latest.current.videoPath) zedDevice().deleteFile(latest.current.videoPath);
    await change({
      videoId: null,
      videoPath: null,
      durationMs: null,
      size: null,
      thumbnail: null,
      recordedAt: null,
    });
  };

  const togglePoint = (i: number) => {
    const covered = new Set(latest.current.covered ?? []);
    if (covered.has(i)) covered.delete(i);
    else covered.add(i);
    change({ covered: [...covered].sort() });
  };

  const capturePhoto = async () => {
    const photo = await capturer.capture('camera');
    if (!photo) return;
    if (latest.current.photo) await removePhoto(app.photos, latest.current.photo);
    await change({ photo: photo as ConsultantPhoto });
  };

  const deletePhoto = async () => {
    if (latest.current.photo) await removePhoto(app.photos, latest.current.photo);
    await change({ photo: null });
  };

  const attach = async () => {
    const missing = ownerVideoMissing(latest.current, t);
    if (missing) return ui.showAlert(missing);
    await save(before => ({ ...before, status: Status.COMPLETED }));
    ui.toast(t('ownerVideo.attached'));
    nav.pop();
  };

  const recorded = !!v.videoPath;
  const ticked = (v.covered ?? []).length >= OWNER_POINT_KEYS.length;
  const durationMs = v.durationMs ?? 0;

  return (
    <Page testID="owner-video">
      <HeroHeader
        title={t('ownerVideo.title')}
        subtitle={t('ownerVideo.subtitle', { Unit: unit })}
        onBack={() => nav.pop()}
        right={
          <Pressable
            hitSlop={12}
            onPress={() => ui.showAlert(t('ownerVideo.note'))}
            accessibilityLabel={t('ownerVideo.infoButton')}
            testID="owner-video-info"
          >
            <ZIcon name="info" size={24} color={C.tInverse} />
          </Pressable>
        }
      />
      <ZScroll contentContainerStyle={z.screenPad}>
        <View style={st.chips}>
          <SoftChip label={t('ownerVideo.chip.mandatory')} fg={C.dangerText} bg={C.dangerBg} />
          <SoftChip label={t('ownerVideo.chip.leadOnly')} fg={C.warningText} bg={C.warningBg} />
          <SoftChip label={t('ownerVideo.chip.endOfHandholding')} fg={C.infoText} bg={C.infoBg} />
        </View>

        {recorded ? (
          <View style={st.player} testID="owner-video-recorded">
            {v.thumbnail ? (
              <Image
                source={{ uri: `data:image/jpeg;base64,${v.thumbnail}` }}
                style={[StyleSheet.absoluteFill, st.poster]}
                resizeMode="cover"
              />
            ) : null}
            <Pressable
              style={st.play}
              onPress={() => v.videoPath && zedDevice().openVideo(v.videoPath)}
              accessibilityLabel={t('ownerVideo.playButton')}
              testID="owner-video-play"
            >
              <ZIcon name="play" size={40} color={C.tInverse} strokeWidth={2} />
            </Pressable>
            <View style={st.scrub}>
              <View
                style={[
                  st.scrubFill,
                  {
                    width: `${Math.min(
                      100,
                      (durationMs / (OWNER_VIDEO_MAX_SECONDS * 1000)) * 100,
                    )}%`,
                  },
                ]}
              />
            </View>
            <View style={st.playerFoot}>
              <Text style={st.time} testID="owner-video-duration">{`${clock(
                durationMs,
              )} / ${clock(OWNER_VIDEO_MAX_SECONDS * 1000)}`}</Text>
              <Text style={st.recordedOn}>
                {t('ownerVideo.recordedOn', { Date: day(v.recordedAt) })}
              </Text>
            </View>
          </View>
        ) : (
          <View style={st.player} testID="owner-video-empty">
            <ZIcon name="video" size={30} color="#9AA4B5" />
            <Text style={st.playerTitle}>{t('ownerVideo.empty.title')}</Text>
            <Text style={st.playerHint}>{t('ownerVideo.empty.hint')}</Text>
            <Pressable
              style={st.recordRing}
              onPress={record}
              accessibilityLabel={t('ownerVideo.empty.recordButton')}
              testID="owner-video-record"
            >
              <View style={st.recordDot} />
            </Pressable>
          </View>
        )}

        <SectionLabel label={t('ownerVideo.coverHeading')} />
        {OWNER_POINT_KEYS.map((point, i) => {
          const on = (v.covered ?? []).includes(i);
          return (
            <Pressable
              key={point}
              style={st.point}
              onPress={() => togglePoint(i)}
              accessibilityRole="checkbox"
              accessibilityState={{ checked: on }}
              testID={`owner-point-${i}`}
            >
              {on ? (
                <View style={st.pointOn}>
                  <ZIcon
                    name="check"
                    size={14}
                    color={C.success}
                    strokeWidth={2.4}
                  />
                </View>
              ) : (
                <View style={st.pointBox} />
              )}
              <Text style={st.pointText}>{t(point)}</Text>
            </Pressable>
          );
        })}

        <SectionLabel label={t('ownerVideo.photo.heading')} />
        <View style={st.photoCard}>
          <View style={{ alignItems: 'center' }}>
            {v.photo ? (
              <Pressable
                style={st.photoTile}
                onPress={() => v.photo && viewPhoto(v.photo)}
                testID="owner-photo"
              >
                <Image
                  source={{ uri: fileUri(v.photo.photoPath ?? '') }}
                  style={StyleSheet.absoluteFill}
                  resizeMode="cover"
                />
                <View style={st.photoPin}>
                  <ZIcon name="map-pin" size={12} color={C.tInverse} />
                </View>
                <Pressable
                  style={st.photoRemove}
                  onPress={deletePhoto}
                  hitSlop={8}
                  accessibilityLabel={t('ownerVideo.photo.removeButton')}
                  testID="owner-photo-remove"
                >
                  <ZIcon
                    name="close"
                    size={12}
                    color={C.tInverse}
                    strokeWidth={2.4}
                  />
                </Pressable>
              </Pressable>
            ) : (
              <Pressable
                style={[st.photoTile, st.photoEmpty]}
                onPress={capturePhoto}
                accessibilityLabel={t('ownerVideo.photo.captureButton')}
                testID="owner-photo-capture"
              >
                <ZIcon name="camera" size={26} color={C.primary} />
              </Pressable>
            )}
            <Text style={st.photoCaption}>
              {v.photo
                ? t('ownerVideo.photo.captionTaken')
                : t('ownerVideo.photo.captionEmpty')}
            </Text>
          </View>
          <View style={{ flex: 1, marginLeft: 16 }}>
            <Text style={st.photoTitle}>{t('ownerVideo.photo.title')}</Text>
            <Text style={[z.muted, { marginTop: 4 }]}>
              {t('ownerVideo.photo.hint')}
            </Text>
            <View style={{ flexDirection: 'row', marginTop: 10 }}>
              {v.photo ? (
                <SoftChip
                  label={t('ownerVideo.photo.captured')}
                  fg={C.successText}
                  bg={C.successBg}
                />
              ) : (
                <SoftChip label={t('ownerVideo.photo.mandatory')} fg={C.dangerText} bg={C.dangerBg} />
              )}
            </View>
          </View>
        </View>

        <SectionLabel label={t('ownerVideo.details.heading')} />
        <Text style={st.fieldTitle}>{t('ownerVideo.details.name')}</Text>
        <Field
          icon="user"
          value={v.name ?? ''}
          onChangeText={name => change({ name }, true)}
          placeholder={t('ownerVideo.details.namePlaceholder')}
          maxLength={200}
          voice
          testID="owner-name"
        />
        <Text style={st.fieldTitle}>{t('ownerVideo.details.designation')}</Text>
        <Field
          icon="award"
          value={v.designation ?? ''}
          onChangeText={designation => change({ designation }, true)}
          placeholder={t('ownerVideo.details.designationPlaceholder')}
          maxLength={200}
          voice
          testID="owner-designation"
        />

        <View
          style={[
            st.note,
            { backgroundColor: recorded ? C.infoBg : C.warningBg },
          ]}
        >
          <ZIcon
            name="upload"
            size={18}
            color={recorded ? C.infoText : C.warningText}
          />
          <Text
            style={[
              st.noteText,
              { color: recorded ? C.infoText : C.warningText },
            ]}
          >
            {t('ownerVideo.note')}
          </Text>
        </View>
      </ZScroll>
      <Footer>
        {recorded ? (
          <>
            <ZButton
              title={t('ownerVideo.retake')}
              variant="outline"
              onPress={retake}
              style={st.footButton}
              testID="owner-video-retake"
            />
            <ZButton
              title={t('ownerVideo.attach')}
              onPress={attach}
              style={[st.footButton, { marginLeft: 12 }]}
              testID="owner-video-attach"
            />
          </>
        ) : (
          <>
            <ZButton
              title={t('ownerVideo.gallery')}
              variant="outline"
              onPress={choose}
              style={st.footButton}
              testID="owner-video-gallery"
            />
            <SubmitButton
              title={t('ownerVideo.startRecording')}
              ready={ticked}
              onPress={record}
              style={[st.footButton, { marginLeft: 12 }]}
              testID="owner-video-start"
            />
          </>
        )}
      </Footer>
    </Page>
  );
}

/** The design's soft chips (Mandatory, Lead only, End of handholding, Captured). */
function SoftChip({
  label,
  fg,
  bg,
  icon,
}: {
  label: string;
  fg: string;
  bg: string;
  icon?: IconName;
}) {
  return (
    <View style={[st.chip, { backgroundColor: bg }]}>
      {icon ? <ZIcon name={icon} size={12} color={fg} /> : null}
      <Text style={[st.chipText, { color: fg }]}>{label}</Text>
    </View>
  );
}

const st = StyleSheet.create({
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginBottom: 14 },
  chip: {
    flexDirection: 'row',
    alignItems: 'center',
    borderRadius: 12,
    paddingHorizontal: 10,
    paddingVertical: 4,
  },
  chipText: { fontSize: 12, fontWeight: '700' },
  player: {
    backgroundColor: '#0F172A',
    borderRadius: 16,
    minHeight: 230,
    alignItems: 'center',
    justifyContent: 'center',
    padding: 16,
    overflow: 'hidden',
  },
  poster: { opacity: 0.55 },
  playerTitle: {
    color: C.tInverse,
    fontSize: 15,
    fontWeight: '700',
    marginTop: 14,
  },
  playerHint: { color: '#CBD5E1', fontSize: 12, marginTop: 4 },
  recordRing: {
    width: 56,
    height: 56,
    borderRadius: 28,
    borderWidth: 3,
    borderColor: '#DC2626',
    alignItems: 'center',
    justifyContent: 'center',
    marginTop: 14,
  },
  recordDot: {
    width: 40,
    height: 40,
    borderRadius: 20,
    backgroundColor: '#DC2626',
  },
  play: { padding: 18, marginBottom: 36 },
  scrub: {
    position: 'absolute',
    left: 20,
    right: 20,
    bottom: 46,
    height: 4,
    borderRadius: 2,
    backgroundColor: 'rgba(255,255,255,0.35)',
  },
  scrubFill: { height: 4, borderRadius: 2, backgroundColor: C.tInverse },
  playerFoot: {
    position: 'absolute',
    left: 20,
    right: 20,
    bottom: 14,
    flexDirection: 'row',
    justifyContent: 'space-between',
    flexWrap: 'wrap',
  },
  time: { color: C.tInverse, fontSize: 12, fontWeight: '700' },
  recordedOn: { color: '#CBD5E1', fontSize: 12 },
  point: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: C.surface,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: C.divider,
    padding: 14,
    marginBottom: 8,
  },
  pointBox: {
    width: 20,
    height: 20,
    borderRadius: 5,
    borderWidth: 1.5,
    borderColor: C.border,
  },
  pointOn: {
    width: 20,
    height: 20,
    borderRadius: 10,
    backgroundColor: C.successBg,
    alignItems: 'center',
    justifyContent: 'center',
  },
  pointText: { flex: 1, marginLeft: 14, fontSize: 13, color: C.tSecondary },
  photoCard: {
    flexDirection: 'row',
    alignItems: 'center',
    backgroundColor: C.surface,
    borderRadius: 14,
    borderWidth: 1,
    borderColor: C.divider,
    padding: 14,
  },
  photoTile: {
    width: 104,
    height: 104,
    borderRadius: 10,
    backgroundColor: C.primaryBg,
    alignItems: 'center',
    justifyContent: 'center',
    overflow: 'hidden',
  },
  photoEmpty: {
    backgroundColor: C.surface,
    borderWidth: 1,
    borderColor: C.divider,
  },
  photoPin: {
    position: 'absolute',
    top: 6,
    right: 6,
    width: 20,
    height: 20,
    borderRadius: 10,
    backgroundColor: C.primaryDark,
    alignItems: 'center',
    justifyContent: 'center',
  },
  photoRemove: {
    position: 'absolute',
    bottom: 6,
    right: 6,
    width: 20,
    height: 20,
    borderRadius: 10,
    backgroundColor: C.danger,
    alignItems: 'center',
    justifyContent: 'center',
  },
  photoCaption: { fontSize: 11, color: C.tSecondary, marginTop: 6 },
  photoTitle: { fontSize: 14, fontWeight: '700', color: C.tPrimary },
  fieldTitle: {
    fontSize: 13,
    fontWeight: '700',
    color: C.tSecondary,
    marginBottom: 6,
    marginLeft: 4,
  },
  note: {
    flexDirection: 'row',
    alignItems: 'flex-start',
    borderRadius: 12,
    padding: 12,
    marginTop: 4,
  },
  noteText: { flex: 1, marginLeft: 10, fontSize: 12, lineHeight: 18 },
  footButton: { flex: 1 },
});
