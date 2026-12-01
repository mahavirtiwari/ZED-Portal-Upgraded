import React, { useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  ensureCameraPermission,
  fileUri,
  removePhoto,
  useNavigation,
  useUi,
  viewPhoto,
  zedDevice,
  type NativeVideo,
} from '@zed/shared';
import { useSa } from '../app/context';
import { useSaPhotoCapture } from '../photo/capture';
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

/** The design's "THE OWNER SHOULD COVER" points. */
export const OWNER_POINTS = [
  'Name of the unit and of the owner',
  'Experience of the ZED handholding support',
  'Key improvements made across the 3 milestones',
  'Benefits realised — quality, cost, energy, safety',
] as const;

export const OWNER_VIDEO_NOTE =
  'The video is attached to Milestone 3 and uploaded during Sync Data. Wi-Fi is recommended.';
export const TICK_POINTS_FIRST =
  'Please go through the points the owner should cover with the owner, and tick each, before recording.';
export const VIDEO_TOO_LONG =
  'The video can be at most 1 minute long. Please record or choose a shorter one.';
export const VIDEO_NOT_MP4 = 'Please choose an MP4 video.';
export const VIDEO_TOO_LARGE =
  'The video is too large to upload. Please record a shorter one.';
export const OWNER_VIDEO_ATTACHED =
  'Owner Video Byte attached to Milestone 3. Sync Data uploads it.';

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
export function ownerVideoMissing(v: OwnerVideo): string | null {
  if (!v.videoPath) return 'Please record the owner video.';
  if ((v.covered ?? []).length < OWNER_POINTS.length)
    return 'Please tick each point the owner covered.';
  if (!v.photo) return 'Please capture the photograph of the owner.';
  if (!v.name?.trim()) return "Please enter the owner's name.";
  if (!v.designation?.trim()) return "Please enter the owner's designation.";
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
  const d = app.details!;
  const capturer = useSaPhotoCapture();
  const [v, setV] = useState<OwnerVideo>(() => ({
    status: Status.TO_START,
    covered: [],
    ...(d.ownerVideo ?? {}),
  }));
  const unit = d.companyProfile?.msmeName ?? app.zedId;

  /** Every change is kept on the phone at once; a change after attaching needs attaching again. */
  const save = async (next: OwnerVideo) => {
    const kept: OwnerVideo = {
      ...next,
      status:
        next.status === Status.COMPLETED
          ? Status.COMPLETED
          : Status.IN_PROGRESS,
    };
    setV(kept);
    d.ownerVideo = kept;
    await app.update();
  };
  const change = (patch: Partial<OwnerVideo>) =>
    save({ ...v, ...patch, status: Status.IN_PROGRESS });

  /** A recorded or chosen video replaces the one before (its file goes). */
  const takeVideo = async (video: NativeVideo | null) => {
    if (!video) return;
    const refuse = (message: string) => {
      zedDevice().deleteFile(video.path);
      ui.showAlert(message);
    };
    if (video.mimeType && !/mp4/i.test(video.mimeType))
      return refuse(VIDEO_NOT_MP4);
    if (video.durationMs > MAX_MS) return refuse(VIDEO_TOO_LONG);
    if (video.size > OWNER_VIDEO_MAX_BYTES) return refuse(VIDEO_TOO_LARGE);
    if (v.videoPath && v.videoPath !== video.path)
      zedDevice().deleteFile(v.videoPath);
    await change({
      videoId: app.saId + Date.now(),
      videoPath: video.path,
      durationMs: video.durationMs,
      size: video.size,
      thumbnail: video.thumbnail || null,
      recordedAt: new Date().toISOString(),
    });
  };

  const record = async () => {
    if ((v.covered ?? []).length < OWNER_POINTS.length)
      return ui.showAlert(TICK_POINTS_FIRST);
    if (!(await ensureCameraPermission()))
      return ui.showAlert('Camera permission is needed to record the owner.');
    try {
      await takeVideo(await zedDevice().captureVideo(OWNER_VIDEO_MAX_SECONDS));
    } catch {
      ui.toast('Unable to record the video');
    }
  };

  const choose = async () => {
    try {
      await takeVideo(await zedDevice().pickVideo());
    } catch {
      ui.toast('Unable to open the video');
    }
  };

  const retake = async () => {
    if (v.videoPath) zedDevice().deleteFile(v.videoPath);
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
    const covered = new Set(v.covered ?? []);
    if (covered.has(i)) covered.delete(i);
    else covered.add(i);
    change({ covered: [...covered].sort() });
  };

  const capturePhoto = async () => {
    const photo = await capturer.capture('camera');
    if (!photo) return;
    if (v.photo) await removePhoto(app.photos, v.photo);
    await change({ photo: photo as ConsultantPhoto });
  };

  const deletePhoto = async () => {
    if (v.photo) await removePhoto(app.photos, v.photo);
    await change({ photo: null });
  };

  const attach = async () => {
    const missing = ownerVideoMissing(v);
    if (missing) return ui.showAlert(missing);
    await save({ ...v, status: Status.COMPLETED });
    ui.toast(OWNER_VIDEO_ATTACHED);
    nav.pop();
  };

  const recorded = !!v.videoPath;
  const ticked = (v.covered ?? []).length >= OWNER_POINTS.length;
  const durationMs = v.durationMs ?? 0;

  return (
    <Page testID="owner-video">
      <HeroHeader
        title="Owner Video Byte"
        subtitle={`${unit} · Milestone 3`}
        onBack={() => nav.pop()}
        right={
          <Pressable
            hitSlop={12}
            onPress={() => ui.showAlert(OWNER_VIDEO_NOTE)}
            accessibilityLabel="About the owner video"
            testID="owner-video-info"
          >
            <ZIcon name="info" size={24} color={C.tInverse} />
          </Pressable>
        }
      />
      <ZScroll contentContainerStyle={z.screenPad}>
        <View style={st.chips}>
          <SoftChip label="Mandatory" fg={C.dangerText} bg={C.dangerBg} />
          <SoftChip label="Lead only" fg={C.warningText} bg={C.warningBg} />
          <SoftChip label="End of handholding" fg={C.infoText} bg={C.infoBg} />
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
              accessibilityLabel="Play the owner video"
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
              <Text style={st.recordedOn}>{`Recorded ${day(
                v.recordedAt,
              )}`}</Text>
            </View>
          </View>
        ) : (
          <View style={st.player} testID="owner-video-empty">
            <ZIcon name="video" size={30} color="#9AA4B5" />
            <Text style={st.playerTitle}>Record the unit owner</Text>
            <Text style={st.playerHint}>Maximum duration 1 minute</Text>
            <Pressable
              style={st.recordRing}
              onPress={record}
              accessibilityLabel="Start recording"
              testID="owner-video-record"
            >
              <View style={st.recordDot} />
            </Pressable>
          </View>
        )}

        <SectionLabel label="The owner should cover" />
        {OWNER_POINTS.map((point, i) => {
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
              <Text style={st.pointText}>{point}</Text>
            </Pressable>
          );
        })}

        <SectionLabel label="Owner photograph" />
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
                  accessibilityLabel="Remove the photograph"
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
                accessibilityLabel="Capture the owner's photograph"
                testID="owner-photo-capture"
              >
                <ZIcon name="camera" size={26} color={C.primary} />
              </Pressable>
            )}
            <Text style={st.photoCaption}>
              {v.photo ? 'Owner' : 'Tap to capture'}
            </Text>
          </View>
          <View style={{ flex: 1, marginLeft: 16 }}>
            <Text style={st.photoTitle}>One photograph of the owner</Text>
            <Text style={[z.muted, { marginTop: 4 }]}>
              Geo-tagged and time stamped
            </Text>
            <View style={{ flexDirection: 'row', marginTop: 10 }}>
              {v.photo ? (
                <SoftChip
                  label="Captured"
                  fg={C.successText}
                  bg={C.successBg}
                />
              ) : (
                <SoftChip label="Mandatory" fg={C.dangerText} bg={C.dangerBg} />
              )}
            </View>
          </View>
        </View>

        <SectionLabel label="Details" />
        <Text style={st.fieldTitle}>Name</Text>
        <Field
          icon="user"
          value={v.name ?? ''}
          onChangeText={name => change({ name })}
          placeholder="Enter name"
          maxLength={200}
          testID="owner-name"
        />
        <Text style={st.fieldTitle}>Designation</Text>
        <Field
          icon="award"
          value={v.designation ?? ''}
          onChangeText={designation => change({ designation })}
          placeholder="Enter designation"
          maxLength={200}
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
            {OWNER_VIDEO_NOTE}
          </Text>
        </View>
      </ZScroll>
      <Footer>
        {recorded ? (
          <>
            <ZButton
              title="Retake"
              variant="outline"
              onPress={retake}
              style={st.footButton}
              testID="owner-video-retake"
            />
            <ZButton
              title="Attach to Milestone 3"
              onPress={attach}
              style={[st.footButton, { marginLeft: 12 }]}
              testID="owner-video-attach"
            />
          </>
        ) : (
          <>
            <ZButton
              title="Choose from gallery"
              variant="outline"
              onPress={choose}
              style={st.footButton}
              testID="owner-video-gallery"
            />
            <SubmitButton
              title="Start Recording"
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
