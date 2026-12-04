import React, { useEffect, useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import {
  fileUri,
  formatDate,
  isNetworkAvailable,
  isSubmitted,
  isSuccess,
  removePhoto,
  useNavigation,
  useRoute,
  useUi,
  viewPhoto,
  zedDevice,
  type Capturer,
  type PhotoData,
  type PhotoStore,
} from '@zed/shared';
import { useSa } from '../app/context';
import { useT } from '../content/texts';
import { queueTraining, submitTraining, trainingSubmitted } from '../flows/submissions';
import { useSaPhotoCapture } from '../photo/capture';
import { isTrainingValid, Status, type ConsultantPhoto, type TrainingDraft, type ZedTrainingInfo } from '../models';
import { usePresentPhotos } from '../ui/inputs';
import { C, Card, Field, HeroHeader, Page, z, ZButton, ZIcon, ZScroll, type IconName } from '../ui/zed';
import { BulletComments, ClockIcon, Footer, SubmitButton, useBulletComment } from './MeetingScreens';

/** Training photos and attendance sheets: 5 of each as before. */
const MAX_PHOTOS = 5;
/** The training topic: the server's column (TrainingInfo.TrainingTopic, 500 characters). */
export const TRAINING_TOPIC_MAX = 500;

/** TrainingOnZedActivity: "Training on ZED", or (handholding) "Training on Handholding Implementation Plan". */
export function TrainingScreen() {
  const app = useSa();
  const ui = useUi();
  const nav = useNavigation();
  const t = useT();
  const { params } = useRoute<{ handholding?: boolean }>();
  const handholding = params.handholding === true;
  const d = app.details!;
  // A copy of the saved training (or a new one) until Proceed stores it. 2026-12-04 (audit M1): with the entries kept before
  // a Back or a killed app (its draft).
  const [info] = useState<ZedTrainingInfo>(() => {
    const stored = handholding ? d.handholdingTraining : d.zedTrainingInfo;
    const copy: ZedTrainingInfo = stored ? { ...stored } : { status: Status.TO_START };
    const draft = copy.draft;
    delete copy.draft;
    return draft ? { ...copy, ...draft } : copy;
  });
  const busy = useRef(false);
  const [topic, setTopic] = useState(info.trainingTopic ?? '');
  const [date, setDate] = useState(info.trainingDate ?? '');
  const [time, setTime] = useState(info.trainingTime ?? '');
  // The remarks as "• point" lines (no limit, as before).
  const remarks = useBulletComment(undefined, info.remarks ?? '');
  const [errors, setErrors] = useState<Set<string>>(new Set());
  const capturer = useSaPhotoCapture();
  const presentPhotos = usePresentPhotos(info.trainingPhoto, app.photos, kept => (info.trainingPhoto = kept));
  const presentSheets = usePresentPhotos(info.attendanceSheet, app.photos, kept => (info.attendanceSheet = kept));
  const [photos, setPhotos] = useState<PhotoData[] | null>(null);
  const [sheets, setSheets] = useState<PhotoData[] | null>(null);
  useEffect(() => {
    if (presentPhotos) setPhotos(presentPhotos);
  }, [presentPhotos]);
  useEffect(() => {
    if (presentSheets) setSheets(presentSheets);
  }, [presentSheets]);
  // The design's shorter title for the handholding training (the section keeps its full name elsewhere).
  const title = handholding ? t('training.title.handholding') : t('training.title.zed');

  // 2026-12-04 (audit M1): the entries are kept half a second after each change, once the photos are shown.
  const baseline = useRef<string | null>(null);
  useEffect(() => {
    if (!photos || !sheets) return;
    const draft: TrainingDraft = { trainingTopic: topic, trainingDate: date, trainingTime: time, remarks: remarks.comment, trainingPhoto: photos as ConsultantPhoto[], attendanceSheet: sheets as ConsultantPhoto[] };
    const json = JSON.stringify(draft);
    if (baseline.current == null) {
      baseline.current = json;
      return;
    }
    if (json === baseline.current) return;
    const timer = setTimeout(() => {
      const holder = (handholding ? d.handholdingTraining : d.zedTrainingInfo) ?? { status: Status.TO_START };
      holder.draft = draft;
      if (handholding) d.handholdingTraining = holder;
      else d.zedTrainingInfo = holder;
      app.update();
    }, 500);
    return () => clearTimeout(timer);
  }, [app, d, handholding, topic, date, time, remarks.comment, photos, sheets]);

  const proceed = async () => {
    // 2026-12-04 (audit H5): a second tap while the first is being handled does nothing.
    if (busy.current) return;
    busy.current = true;
    try {
      await proceedOnce();
    } finally {
      busy.current = false;
    }
  };

  const proceedOnce = async () => {
    const remarksText = remarks.final();
    if (remarksText == null) return;
    // collectEnteredData (the helpers mark the required fields left empty)
    info.trainingTopic = topic.trim() ? topic.trim() : null;
    info.trainingDate = date || null;
    info.trainingTime = time || null;
    info.remarks = remarksText.trim() ? remarksText : null;
    setErrors(new Set(Object.entries({ topic, date, time, remarks: remarksText }).filter(([, v]) => v.trim() === '').map(([k]) => k)));
    if (!isTrainingValid(info)) return ui.snackbar(t('messages.dataError'));

    // Stored without its draft: the entries are the training's own now.
    delete info.draft;
    baseline.current = null;
    if (handholding) d.handholdingTraining = info;
    else d.zedTrainingInfo = info;
    await app.update();

    if (!(await isNetworkAvailable())) {
      // New: sent by the sync queue when the connection returns (the legacy waited for the next Proceed online).
      await queueTraining(app, handholding);
      ui.alert(t('training.savedLocallyTitle'), t('messages.networkSavedLocally'), [{ text: t('common.ok'), onPress: () => nav.pop() }], false);
      return;
    }
    ui.showLoading();
    const { response, error } = await submitTraining(app, info, handholding);
    ui.hideLoading();
    if (error) return ui.showAlert(error);
    if (response && isSuccess(response)) {
      await trainingSubmitted(app, info);
      ui.toast(t('messages.dataSubmitted'));
      nav.pop();
    } else if (response?.errorMessage) {
      ui.toast(response.errorMessage);
    }
  };

  /** DateInputHelper: the picker limited to today on (yyyy-MM-dd). */
  const pickDate = async () => {
    const picked = await zedDevice().pickDateInRange(date || null, Date.now() - 1000, -1);
    if (picked) setDate(picked);
  };
  /**
   * 2026-12-04 (the user: "Time should be auto captured"): the training time is taken with the first photo (attendance sheet
   * or training photograph) and cannot be edited; with every photo removed again, the next first photo takes it anew.
   */
  const stampTime = (nextSheets: PhotoData[], nextPhotos: PhotoData[]) => {
    const count = nextSheets.length + nextPhotos.length;
    if (count > 0 && !time) setTime(formatDate(new Date(), 'h:mm a'));
    else if (count === 0) setTime('');
  };

  const err = (k: string) => (errors.has(k) ? t('input.required') : null);
  const ready =
    topic.trim() !== '' && date !== '' && time !== '' && (remarks.comment.trim() !== '' || remarks.point.trim() !== '') && !!photos?.length && !!sheets?.length;
  return (
    <Page testID="training">
      <HeroHeader title={title} subtitle={app.zedId} onBack={() => nav.pop()} />
      <ZScroll contentContainerStyle={z.screenPad} keyboardShouldPersistTaps="handled">
        <Field
          label={t('training.topic')}
          icon="document"
          placeholder={t('training.topicPlaceholder')}
          value={topic}
          onChangeText={setTopic}
          maxLength={TRAINING_TOPIC_MAX}
          multiline
          error={err('topic')}
          required
          style={styles.topic}
          testID="training-topic"
        />
        <PickerField label={t('training.date')} icon="calendar" value={date} placeholder={t('training.datePlaceholder')} onPress={pickDate} error={err('date')} testID="training-date" />

        <Card style={[styles.card, err('time') ? { borderColor: C.danger, borderWidth: 1 } : null]} testID="training-time-card">
          <View style={z.rowCenter}>
            <ClockIcon size={18} color={C.primaryDark} />
            <View style={{ flex: 1, marginLeft: 10 }}>
              <Text style={styles.cardTitle}>
                {t('training.time').toUpperCase()}
                <Text style={styles.star}> *</Text>
              </Text>
              <Text style={time ? styles.timeValue : styles.timeHint} testID="training-time">
                {time || t('training.timeAuto')}
              </Text>
            </View>
            <View style={styles.autoChip}>
              <ZIcon name="lock" size={11} color={C.successText} />
              <Text style={styles.autoText}>{t('training.auto')}</Text>
            </View>
          </View>
        </Card>

        {sheets ? (
          <PhotoCard
            label={t('training.attendanceRecord')}
            caption={t('training.attendanceSheet')}
            photos={sheets}
            onChange={l => (setSheets(l), (info.attendanceSheet = l as ConsultantPhoto[]), stampTime(l, photos ?? []))}
            capturer={capturer}
            store={app.photos}
            testID="training-sheet"
          />
        ) : null}

        {photos ? (
          <PhotoCard
            label={t('training.photographs')}
            caption={t('training.session')}
            photos={photos}
            onChange={l => (setPhotos(l), (info.trainingPhoto = l as ConsultantPhoto[]), stampTime(sheets ?? [], l))}
            capturer={capturer}
            store={app.photos}
            testID="training-photo"
          />
        ) : null}

        <Card style={styles.card} testID="training-remarks-card">
          <Text style={[styles.cardTitle, { marginBottom: 8 }]}>
            {t('training.remarks').toUpperCase()}
            <Text style={styles.star}> *</Text>
          </Text>
          <BulletComments b={remarks} placeholder={t('training.remarksPlaceholder')} error={err('remarks')} testID="training-remarks" />
        </Card>
      </ZScroll>
      <Footer testID="training-footer">
        <View style={z.rowCenter}>
          <ZButton title={t('common.back')} variant="ghost" onPress={() => nav.pop()} style={styles.back} testID="training-footer-back" />
          <SubmitButton title={t('common.submit')} ready={ready} onPress={proceed} style={{ flex: 1, marginLeft: 12 }} testID="training-footer-proceed" />
        </View>
      </Footer>
    </Page>
  );
}

/** A read-only field that opens a picker (date / time): icon, value or placeholder, chevron. */
function PickerField({
  label,
  icon,
  clock,
  value,
  placeholder,
  onPress,
  error,
  testID,
}: {
  label: string;
  icon?: IconName;
  clock?: boolean;
  value: string;
  placeholder: string;
  onPress: () => void;
  error?: string | null;
  testID: string;
}) {
  return (
    <View style={{ marginBottom: 14 }} testID={`${testID}-box`}>
      <Text style={styles.fieldLabel}>
        {label.toUpperCase()}
        <Text style={styles.star}> *</Text>
      </Text>
      <Pressable style={[styles.picker, error ? { borderColor: C.danger } : null]} onPress={onPress} accessibilityRole="button" testID={testID}>
        {clock ? <ClockIcon size={18} color={C.tMuted} /> : <ZIcon name={icon ?? 'calendar'} size={18} color={C.tMuted} />}
        <Text style={[styles.pickerText, !value && { color: C.tMuted }]}>{value || placeholder}</Text>
        <ZIcon name="chevron-down" size={18} color={C.tSecondary} />
      </Pressable>
      {error ? <Text style={styles.error}>{error}</Text> : null}
    </View>
  );
}

/**
 * PhotosHelper (as PhotosField: camera only, up to 5, delete until submitted, tap to view). 2026-12-04 (the user: "Make the
 * capture button here with camera icon"): ZED SA's capture box (camera, a Capture button, the geo-tag note), then the photos
 * as thumbnails with their time and the camera tile while there is room.
 */
function PhotoCard({
  label,
  caption,
  photos,
  onChange,
  capturer,
  store,
  testID,
}: {
  label: string;
  caption: string;
  photos: PhotoData[];
  onChange: (photos: PhotoData[]) => void;
  capturer: Capturer;
  store: PhotoStore;
  testID: string;
}) {
  const t = useT();
  const add = async () => {
    const photo = await capturer.capture('camera');
    if (!photo) return;
    onChange([...photos, photo]);
  };
  const canAdd = photos.length < MAX_PHOTOS && !photos.some(p => p.isPdf);
  return (
    <Card style={styles.card} testID={testID}>
      <View style={styles.cardHead}>
        <Text style={styles.cardTitle}>
          {label.toUpperCase()}
          <Text style={styles.star}> *</Text>
        </Text>
        <Text style={styles.count} testID={`${testID}-count`}>{`${photos.length}/${MAX_PHOTOS}`}</Text>
      </View>
      {photos.length === 0 ? (
        <View style={styles.photoBox}>
          <ZIcon name="camera" size={28} color={C.primaryDark} />
          <Pressable style={({ pressed }) => [styles.captureButton, pressed && { opacity: 0.85 }]} onPress={add} accessibilityRole="button" testID={`${testID}-add`}>
            <ZIcon name="camera" size={16} color={C.tInverse} />
            <Text style={styles.captureButtonText}>{t('training.capture')}</Text>
          </Pressable>
          <View style={[z.rowCenter, { marginTop: 10 }]}>
            <ZIcon name="map-pin" size={12} color={C.tMuted} />
            <Text style={[z.muted, { marginLeft: 4, flexShrink: 1 }]}>{t('training.geoTagged')}</Text>
          </View>
        </View>
      ) : (
        <View style={styles.grid}>
          {photos.map(photo => (
            <Pressable key={photo.photoId} style={styles.thumb} onPress={() => viewPhoto(photo)} accessibilityLabel={caption} testID={`${testID}-photo`}>
              {photo.isPdf ? (
                <View style={[StyleSheet.absoluteFill, styles.pdf]}>
                  <ZIcon name="document" size={24} color={C.primaryDark} />
                </View>
              ) : (
                <Image source={{ uri: fileUri(photo.photoPath ?? '') }} style={StyleSheet.absoluteFill} resizeMode="cover" />
              )}
              {photo.timeStamp ? (
                <View style={styles.thumbBar}>
                  <Text style={styles.thumbText}>{photo.timeStamp.replace(/^.*\d{4}\s+/, '')}</Text>
                </View>
              ) : null}
              {isSubmitted(photo) ? (
                <View style={[styles.corner, { backgroundColor: C.success }]}>
                  <ZIcon name="check" size={12} color={C.tInverse} />
                </View>
              ) : (
                <Pressable
                  style={[styles.corner, { backgroundColor: C.danger }]}
                  onPress={async () => {
                    onChange(photos.filter(p => p.photoId !== photo.photoId));
                    await removePhoto(store, photo);
                  }}
                  hitSlop={8}
                  accessibilityLabel={t('training.deletePhoto')}
                  testID={`${testID}-delete`}
                >
                  <ZIcon name="close" size={12} color={C.tInverse} />
                </Pressable>
              )}
            </Pressable>
          ))}
          {canAdd ? (
            <Pressable style={({ pressed }) => [styles.thumb, styles.addTile, pressed && { opacity: 0.85 }]} onPress={add} accessibilityRole="button" testID={`${testID}-add`}>
              <ZIcon name="camera" size={22} color={C.tInverse} />
              <Text style={styles.addText}>{t('training.captureAnother')}</Text>
            </Pressable>
          ) : null}
        </View>
      )}
    </Card>
  );
}

const styles = StyleSheet.create({
  topic: { marginBottom: 14 },
  fieldLabel: { fontSize: 12, fontWeight: '600', color: C.tSecondary, marginBottom: 6 },
  picker: { flexDirection: 'row', alignItems: 'center', borderColor: C.border, borderWidth: 1, borderRadius: 10, backgroundColor: C.surface, paddingHorizontal: 12, minHeight: 48 },
  pickerText: { flex: 1, fontSize: 15, color: C.tPrimary, marginLeft: 10 },
  error: { color: C.danger, fontSize: 12, marginTop: 4 },
  // 2026-12-04: the cards of ZED SA's capture screens.
  card: { marginBottom: 14 },
  cardHead: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 8, gap: 8 },
  cardTitle: { fontSize: 12, fontWeight: '800', color: C.tSecondary, letterSpacing: 0.5, flexShrink: 1 },
  star: { color: C.danger },
  count: { fontSize: 12, fontWeight: '700', color: C.primaryDark },
  timeValue: { fontSize: 15, fontWeight: '700', color: C.tPrimary, marginTop: 2 },
  timeHint: { fontSize: 13, color: C.tSecondary, marginTop: 2 },
  autoChip: { flexDirection: 'row', alignItems: 'center', gap: 3, borderRadius: 10, backgroundColor: C.successBg, paddingHorizontal: 8, paddingVertical: 3 },
  autoText: { fontSize: 11, fontWeight: '700', color: C.successText },
  photoBox: { borderRadius: 12, borderWidth: 1.5, borderColor: C.border, borderStyle: 'dashed', alignItems: 'center', justifyContent: 'center', paddingVertical: 18, paddingHorizontal: 12 },
  captureButton: { flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 6, marginTop: 10, minWidth: 140, minHeight: 40, paddingHorizontal: 22, borderRadius: 10, backgroundColor: C.primaryDark },
  captureButtonText: { fontSize: 14, fontWeight: '700', color: C.tInverse, textAlign: 'center' },
  grid: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  thumb: { width: '31%', aspectRatio: 1, borderRadius: 10, overflow: 'hidden', backgroundColor: C.muted },
  pdf: { alignItems: 'center', justifyContent: 'center', backgroundColor: C.primaryBg },
  thumbBar: { position: 'absolute', left: 0, right: 0, bottom: 0, backgroundColor: 'rgba(15,23,42,0.72)', paddingHorizontal: 4, paddingVertical: 2 },
  thumbText: { fontSize: 11, fontWeight: '700', color: C.tInverse, textAlign: 'center' },
  corner: { position: 'absolute', top: 4, left: 4, width: 22, height: 22, borderRadius: 11, alignItems: 'center', justifyContent: 'center' },
  addTile: { backgroundColor: C.primaryDark, alignItems: 'center', justifyContent: 'center', padding: 4 },
  addText: { fontSize: 11, fontWeight: '700', color: C.tInverse, marginTop: 4, textAlign: 'center' },
  back: { width: 104, minHeight: 52, borderRadius: 12 },
});
