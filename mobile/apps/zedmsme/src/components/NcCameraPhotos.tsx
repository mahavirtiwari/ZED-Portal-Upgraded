import React, { useRef, useState } from 'react';
import { Image, Pressable, StyleSheet, Text, View } from 'react-native';
import { fileUri, photoCoordinates, removePhoto, viewPhoto, type Capturer, type PhotoData, type PhotoStore } from '@zed/shared';
import { usePlain } from './NcHelp';

/**
 * 2026-12-21 (approved design msme-app-nc-reply-design.html; the user: "There is no file upload. Applicant have to capture the real
 * picture through the camera"): the reply's evidence photos, taken live with the camera only (no gallery, no file, no PDF), stamped
 * with the date, time and location as every photo of the app (usePhotoCapture). Thumbnails with their stamp and ×, and an Add tile.
 */
export function NcCameraPhotos({
  photos,
  onChange,
  capturer,
  store,
  max = 5,
  label: ownLabel,
  testID = 'nc-reply-photos',
}: {
  photos: PhotoData[];
  onChange: (photos: PhotoData[]) => void;
  capturer: Capturer;
  store: PhotoStore;
  max?: number;
  /** 2026-12-21: the heading instead of "Photos of the evidence" (an NC on an Admin's photo field: the field's own label). */
  label?: string | null;
  testID?: string;
}) {
  const evidenceLabel = usePlain('app.msme.nc.reply.photos');
  const label = ownLabel?.trim() || evidenceLabel;
  const count = usePlain('app.msme.nc.reply.photoCount', { Count: photos.length, Max: max });
  const take = usePlain('app.msme.nc.reply.takePhoto');
  const hint = usePlain('app.msme.nc.reply.photoHint');
  const add = usePlain('app.msme.nc.reply.addPhoto');
  const opening = usePlain('app.msme.nc.reply.opening');
  // One capture at a time (the camera can take a few seconds to open).
  const busy = useRef(false);
  const [open, setOpen] = useState(false);
  const full = photos.length >= max;

  const capture = async () => {
    if (busy.current || full) return;
    busy.current = true;
    setOpen(true);
    try {
      // The camera only: never 'gallery' or 'pdf'.
      const photo = await capturer.capture('camera');
      if (photo) onChange([...photos, photo]);
    } finally {
      busy.current = false;
      setOpen(false);
    }
  };

  return (
    <View testID={testID}>
      <View style={styles.labelRow}>
        <Text style={styles.label}>
          {label}
          <Text style={styles.star}> *</Text>
        </Text>
        <Text style={styles.count} testID={`${testID}-count`}>{count}</Text>
      </View>
      {!full ? (
        <Pressable
          style={({ pressed }) => [styles.take, pressed && styles.pressed, open && styles.disabled]}
          onPress={capture}
          disabled={open}
          accessibilityRole="button"
          testID={`${testID}-camera`}>
          <Text style={styles.takeText}>{open ? opening : take}</Text>
        </Pressable>
      ) : null}
      {hint ? <Text style={styles.hint}>{hint}</Text> : null}
      <View style={styles.grid}>
        {photos.map(p => (
          <View key={p.photoId} style={styles.tile} testID={`${testID}-photo`}>
            <Pressable onPress={() => viewPhoto(p)} style={styles.thumbBox}>
              <Image source={{ uri: fileUri(p.photoPath ?? '') }} style={styles.thumb} resizeMode="cover" />
              <View style={styles.stamp}>
                <Text style={styles.stampText}>{p.timeStamp ?? ''}</Text>
                {photoCoordinates(p.latitude, p.longitude) ? <Text style={styles.stampText}>{photoCoordinates(p.latitude, p.longitude)}</Text> : null}
              </View>
            </Pressable>
            <Pressable
              style={styles.remove}
              onPress={async () => {
                onChange(photos.filter(x => x.photoId !== p.photoId));
                await removePhoto(store, p);
              }}
              accessibilityRole="button"
              accessibilityLabel="Remove photo"
              testID={`${testID}-delete`}>
              <Text style={styles.removeText}>×</Text>
            </Pressable>
          </View>
        ))}
        {!full ? (
          <Pressable style={[styles.tile, styles.addTile]} onPress={capture} disabled={open} accessibilityRole="button" testID={`${testID}-add`}>
            <Text style={styles.addPlus}>+</Text>
            <Text style={styles.addText}>{add}</Text>
          </Pressable>
        ) : null}
      </View>
    </View>
  );
}

const TEAL = '#0f7c76';

const styles = StyleSheet.create({
  labelRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginBottom: 8 },
  label: { flex: 1, fontSize: 14, fontWeight: 'bold', color: '#1d2327' },
  star: { color: '#c0392b' },
  count: { fontSize: 12, fontWeight: 'bold', color: '#5b6b70' },
  take: { backgroundColor: TEAL, borderRadius: 8, paddingVertical: 12, paddingHorizontal: 14, alignItems: 'center' },
  takeText: { color: '#ffffff', fontSize: 15, fontWeight: 'bold' },
  pressed: { opacity: 0.85 },
  disabled: { opacity: 0.6 },
  hint: { fontSize: 12, color: '#5b6b70', marginTop: 6 },
  grid: { flexDirection: 'row', flexWrap: 'wrap', marginTop: 10, marginHorizontal: -4 },
  tile: { width: 96, height: 96, margin: 4, borderRadius: 8, overflow: 'hidden', backgroundColor: '#e9eef0' },
  thumbBox: { flex: 1 },
  thumb: { width: '100%', height: '100%' },
  stamp: { position: 'absolute', left: 0, right: 0, bottom: 0, backgroundColor: 'rgba(0,0,0,0.55)', paddingHorizontal: 4, paddingVertical: 2 },
  stampText: { color: '#ffffff', fontSize: 11 },
  remove: {
    position: 'absolute',
    top: 3,
    right: 3,
    width: 24,
    height: 24,
    borderRadius: 12,
    backgroundColor: 'rgba(0,0,0,0.6)',
    alignItems: 'center',
    justifyContent: 'center',
  },
  removeText: { color: '#ffffff', fontSize: 16, fontWeight: 'bold', lineHeight: 18 },
  addTile: { borderWidth: 1, borderStyle: 'dashed', borderColor: TEAL, backgroundColor: '#f2f9f8', alignItems: 'center', justifyContent: 'center' },
  addPlus: { fontSize: 24, color: TEAL, fontWeight: 'bold' },
  addText: { fontSize: 12, color: TEAL, fontWeight: 'bold' },
});
