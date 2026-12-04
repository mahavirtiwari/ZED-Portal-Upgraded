import React from 'react';
import { Text } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { UiHost } from '../src/ui/UiHost';
import { PhotosField } from '../src/ui/components/PhotosField';
import { EVIDENCE_NAME_MAX, evidenceNameTooLong, photoCoordinates } from '../src/photo/evidenceName';
import type { Capturer } from '../src/photo/usePhotoCapture';
import type { PhotoStore } from '../src/db/photoStore';
import { AppTexts } from '../src/content/appTexts';
import { AppTextsProvider } from '../src/content/AppTextsContext';

// 2026-12-03 (the owner): picture names at most 100 characters; "Captured on" and the coordinates on one line under each photo.

const texts = (r: ReactTestRenderer.ReactTestRenderer) => r.root.findAll(n => n.type === Text).map(n => [n.props.children].flat().join(''));

describe('photo captions', () => {
  it('limits a picture name to 100 characters (trimmed) and writes coordinates with 5 decimals', () => {
    expect(EVIDENCE_NAME_MAX).toBe(100);
    expect(evidenceNameTooLong('n'.repeat(100))).toBe(false);
    expect(evidenceNameTooLong('n'.repeat(101))).toBe(true);
    expect(photoCoordinates('28.5685772', '77.2198576')).toBe('28.56858, 77.21986');
    expect(photoCoordinates('', '')).toBeNull();
    expect(photoCoordinates('0', '0')).toBeNull();
  });

  it('lists each photo with its name, "Captured on" and its coordinates on their own line', () => {
    const photos = [
      { photoId: 'a', name: 'Boiler', timeStamp: 'Dec 02, 2026 5:57 PM', latitude: '28.5685772', longitude: '77.2198576', associatedId: 'x', status: 0, isPdf: false, photoPath: '/a.jpg' },
      { photoId: 'b', name: 'Gate', timeStamp: 'Dec 02, 2026 6:01 PM', latitude: null, longitude: null, associatedId: 'x', status: 0, isPdf: false, photoPath: '/b.jpg' },
    ];
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <SafeAreaProvider initialMetrics={{ frame: { x: 0, y: 0, width: 360, height: 760 }, insets: { top: 0, left: 0, right: 0, bottom: 0 } }}>
          <UiHost>
            <PhotosField photos={photos} onChange={() => undefined} capturer={{} as Capturer} store={{} as PhotoStore} maxPhotos={2} testID="tour" />
          </UiHost>
        </SafeAreaProvider>,
      );
    });
    expect(texts(r)).toEqual(expect.arrayContaining(['Boiler\nCaptured on Dec 02, 2026 5:57 PM', '28.56858, 77.21986', 'Gate\nCaptured on Dec 02, 2026 6:01 PM']));
    expect(r.root.findAll(n => n.props.testID === 'tour-coords' && n.type === Text)).toHaveLength(1);
  });

  // 2026-12-04 (audit L2): the app's Admin texts (`<app>.photos.*`) replace the field's wording.
  it("takes the app's own wording when the app has it", () => {
    const photos = [{ photoId: 'a', name: 'Boiler', timeStamp: 'Dec 02, 2026 5:57 PM', latitude: null, longitude: null, associatedId: 'x', status: 0, isPdf: false, photoPath: '/a.jpg' }];
    const appTexts = new AppTexts(null, { 'app.consultant.photos.capturedOn': 'Taken {{Time}}', 'app.consultant.photos.add': 'Add photo' });
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <SafeAreaProvider initialMetrics={{ frame: { x: 0, y: 0, width: 360, height: 760 }, insets: { top: 0, left: 0, right: 0, bottom: 0 } }}>
          <AppTextsProvider texts={appTexts} app="app.consultant">
            <UiHost>
              <PhotosField photos={photos} onChange={() => undefined} capturer={{} as Capturer} store={{} as PhotoStore} maxPhotos={2} testID="tour" />
            </UiHost>
          </AppTextsProvider>
        </SafeAreaProvider>,
      );
    });
    expect(texts(r)).toEqual(expect.arrayContaining(['Boiler\nTaken Dec 02, 2026 5:57 PM', 'ADD PHOTO']));
  });
});
