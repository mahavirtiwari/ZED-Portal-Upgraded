import { HttpTestingController } from '@angular/common/http/testing';
import { LOGIN_SCOPE_API } from './login-scope';

/**
 * Specs: http.verify() after answering the filter bars' read of the login scope (LoginScopeService, 2026-12-12) with "no limit",
 * for the pages whose tests sign in a Master Admin, Dashboard Admin, Ministry, DFO or sub-user.
 */
export function verifyHttp(http: HttpTestingController): void {
  for (const r of http.match(LOGIN_SCOPE_API)) r.flush({ states: [], levels: [], sector: null });
  http.verify();
}
