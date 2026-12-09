import { Component, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';

/** An app's readiness for the sign-in token enforcement (GET api/staff/settings/app-tokens). */
export interface AppTokenRow {
  app: string;
  mode: string;
  users7: number;
  users30: number;
  lastAt: string | null;
  ready: boolean;
}

/**
 * 2026-11-27 (the owner: prepare the MSME app token enforcement): the calls each app made without a valid sign-in token.
 * 2026-12-09 (the user: "Please check this section and redesign"): its own tab of Server Logs, in plain words; the setting's
 * name is kept in the "How to switch it on" note for whoever changes the server settings.
 */
@Component({
  selector: 'zed-server-logs-tokens',
  imports: [TextPipe],
  template: `
    <section class="zed-card sl-tokens" aria-labelledby="sl-tokens-h">
      <h4 id="sl-tokens-h">{{ 'Mobile app sign-in tokens' | t: 'staff.serverLogs.tokens.title' }}</h4>
      <p class="page-sub">{{ 'Units and users whose app called the server without a valid sign-in token. Older installed apps never send one. When an app shows none for 30 days, its token check can be switched on without refusing anyone.' | t: 'staff.serverLogs.tokens.plain' }}</p>
      <div class="tok-cards">
        @for (a of apps(); track a.app) {
          <article class="tok-card" [class.ready]="a.ready || a.mode === 'Enforce'">
            <header>
              <strong>{{ appName(a.app) }}</strong>
              <span class="status-badge" [class.is-active]="a.mode === 'Enforce'" [class.is-pending]="a.mode !== 'Enforce'">{{ a.mode === 'Enforce'
                ? ('Token checked' | t: 'staff.serverLogs.tokens.mode.enforce') : ('Watching only' | t: 'staff.serverLogs.tokens.mode.monitor') }}</span>
            </header>
            <dl>
              <div><dt>{{ 'Without a token, 7 days' | t: 'staff.serverLogs.tokens.column.week' }}</dt><dd>{{ '{users} units / users' | t: 'staff.serverLogs.tokens.count' : { users: a.users7 } }}</dd></div>
              <div><dt>{{ 'Without a token, 30 days' | t: 'staff.serverLogs.tokens.column.month' }}</dt><dd>{{ '{users} units / users' | t: 'staff.serverLogs.tokens.count' : { users: a.users30 } }}</dd></div>
              <div><dt>{{ 'Last seen' | t: 'staff.serverLogs.tokens.column.last' }}</dt><dd>{{ a.lastAt ? shown(a.lastAt) : '—' }}</dd></div>
            </dl>
            <footer>
              @if (a.mode === 'Enforce') { {{ 'Enforced' | t: 'staff.serverLogs.tokens.enforced' }} }
              @else if (a.ready) { <span class="status-badge is-success">{{ 'Yes: none in 30 days' | t: 'staff.serverLogs.tokens.readyYes' }}</span> }
              @else { <span class="status-badge is-pending">{{ 'Not yet' | t: 'staff.serverLogs.tokens.readyNo' }}</span> }
            </footer>
          </article>
        }
      </div>
      <details class="tok-how">
        <summary>{{ 'How to switch the token check on' | t: 'staff.serverLogs.tokens.how' }}</summary>
        <p>{{ 'In the Main and MobileMain settings on the server, set Mobile__AppTokens__Apps__{APP} = Enforce (APP: MSME, RA, SA or SURV).' | t: 'staff.serverLogs.tokens.howText' }}</p>
      </details>
    </section>
  `,
  styles: `
    .sl-tokens { padding: 16px; }
    .sl-tokens h4 { font-size: 16px; font-weight: 700; margin: 0 0 4px; }
    .tok-cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(250px, 1fr)); gap: 12px; margin-top: 12px; }
    .tok-card { border: 1px solid #dfe9ea; border-left: 4px solid #e0a43a; border-radius: 10px; padding: 12px 14px; background: #fff; }
    .tok-card.ready { border-left-color: #2e9a57; }
    .tok-card header { display: flex; justify-content: space-between; align-items: flex-start; gap: 8px; }
    .tok-card strong { color: #17373b; font-size: 14px; overflow-wrap: anywhere; }
    .tok-card dl { margin: 10px 0; display: grid; gap: 6px; }
    .tok-card dl div { display: flex; justify-content: space-between; gap: 8px; font-size: 13px; }
    .tok-card dt { color: #5f6f70; font-weight: 500; }
    .tok-card dd { margin: 0; font-weight: 700; color: #23474a; text-align: right; }
    .tok-how { margin-top: 12px; font-size: 13px; color: #5f6f70; }
    .tok-how summary { cursor: pointer; font-weight: 600; color: #23656b; }
    .tok-how p { margin: 6px 0 0; overflow-wrap: anywhere; }
  `,
})
export class ServerLogsTokens {
  readonly apps = input.required<AppTokenRow[]>();

  protected appName(app: string): string {
    switch (app) {
      case 'MSME': return t('staff.serverLogs.tokens.app.msme', 'ZED MSME app');
      case 'RA': return t('staff.serverLogs.tokens.app.ra', 'Remote assessment app');
      case 'SA': return t('staff.serverLogs.tokens.app.sa', 'Site assessor / consultant app');
      case 'SURV': return t('staff.serverLogs.tokens.app.surv', 'Bronze surveillance app');
      default: return app;
    }
  }

  /** MobileDeviceEvents.At is the server's local (India) time: shown as stored, "27-11-2026 14:05". */
  protected shown(at: string): string {
    const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})/.exec(at);
    return m ? `${m[3]}-${m[2]}-${m[1]} ${m[4]}:${m[5]}` : at;
  }
}
