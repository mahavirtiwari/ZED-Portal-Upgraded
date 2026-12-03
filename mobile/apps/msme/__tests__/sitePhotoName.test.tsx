import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { UiHost } from '@zed/shared';
import { SitePhotoNameDialog } from '@zed/bronze-surveillance/src/screens/SurveillanceScreens';

// 2026-12-03 (the owner): "restrict evidence Name maximum by 100 character everywhere including all mobile app" (the Bronze
// surveillance site tour photo name, also in ZED SA).

describe('Site Tour Photo Name', () => {
  it('takes at most 100 characters and needs a name', () => {
    const done = jest.fn();
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <UiHost>
          <SitePhotoNameDialog onDone={done} />
        </UiHost>,
      );
    });
    const input = r.root.findAll(n => n.props.testID === 'site-photo-name-input' && typeof n.props.onChangeText === 'function')[0]!;
    expect(input.props.maxLength).toBe(100);
    const pressDone = () => act(() => r.root.findAll(n => n.props.testID === 'site-photo-name-done' && typeof n.props.onPress === 'function')[0]!.props.onPress());
    pressDone();
    expect(done).not.toHaveBeenCalled();
    act(() => input.props.onChangeText('Boiler room'));
    pressDone();
    expect(done).toHaveBeenCalledWith('Boiler room');
  });
});
