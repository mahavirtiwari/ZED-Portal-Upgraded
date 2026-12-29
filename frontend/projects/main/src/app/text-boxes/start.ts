import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Starts the two rules of every text box (2026-12-30): no emoji (text-boxes.ts) and the mic of the comment boxes (voice-typing.ts).
 * Both are loaded as the page starts, in files of their own: the main bundle stays under its 1 MB limit.
 */
let plainBody: (<T>(body: T) => T) | null = null;

export async function startTextBoxes(win: Window): Promise<void> {
  try {
    const m = await import('./text-boxes');
    m.watchTextBoxes(win.document);
    plainBody = m.plainBody;
    // The mic only where the browser can listen (not Firefox).
    if ('SpeechRecognition' in win || 'webkitSpeechRecognition' in win) (await import('./voice-typing')).voiceTyping(win.document);
  } catch {
    // The pages work without them; the server refuses emoji all the same.
  }
}

/** What the pages send, without emoji. */
export const plainTextInterceptor: HttpInterceptorFn = (req, next) => {
  const body = plainBody ? plainBody(req.body) : req.body;
  return next(body === req.body ? req : req.clone({ body }));
};
