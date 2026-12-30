import { Alert, type AlertButton } from 'react-native';
import { twoViews, type SceneName } from './twoViews';

/**
 * The phone for a picture that is checked (2026-12-30, realPicture.ts): the check sees `scene` from two places, and the messages
 * of the check are answered with their right-hand button. `messages`: every other message shown, unanswered (the test answers it).
 */
export function steppedCamera(device: object, scene: SceneName | (() => SceneName) = 'machine in a hall') {
  const b64 = (b: Uint8Array) => Buffer.from(b).toString('base64');
  const steps: string[] = [];
  const messages: { title: string | null; message: string | null; buttons: AlertButton[] }[] = [];
  // Drawing a scene takes seconds: once each.
  const drawn = new Map<SceneName, ReturnType<typeof twoViews>>();
  let n = 0;
  (device as Record<string, unknown>).greyPicture = async () => {
    const name = typeof scene === 'string' ? scene : scene();
    const pair = drawn.get(name) ?? twoViews(name, 1);
    drawn.set(name, pair);
    const p = n++ % 2 ? pair.second : pair.first;
    return { width: p.width, height: p.height, grey: b64(p.data), detail: b64(p.detail!), detailSize: p.detailSize!, focal35: 0 };
  };
  const alert = jest.spyOn(Alert, 'alert').mockImplementation((title, message, buttons = []) => {
    if (/step|not accepted|picture again/i.test(title ?? '')) {
      steps.push(title!);
      setTimeout(() => buttons[buttons.length - 1]?.onPress?.(), 0);
    } else messages.push({ title, message: message ?? null, buttons });
  });
  return { steps, messages, alert };
}
