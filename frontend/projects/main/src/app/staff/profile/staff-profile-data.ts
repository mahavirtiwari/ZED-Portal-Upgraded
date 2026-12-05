import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { AuthService, CurrentUser } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { t } from '../../content/page-text';

/** The agency or Consultant Organisation that created an assessor / consultant. */
export interface ProfileOrganisation {
  userId: string;
  name: string | null;
  spocName: string | null;
  email: string | null;
  mobileNo: string | null;
}

export interface ProfileNicSector {
  code: string;
  name: string | null;
}

export interface AssessorScopeView {
  /** The levels and the modes ticked for each; null where the portal has no levels (Consultancy). */
  levels: { level: string; name: string; modes: string[] }[] | null;
  /** Empty: every state. */
  states: string[];
  /** Empty: every NIC sector. */
  nicSectors: ProfileNicSector[];
  sectorActivity: string | null;
}

export interface AgencyScopeView {
  desktopVerification: boolean;
  siteVerification: boolean;
  financialVerification: boolean;
  /** Main: every enabled level and whether the agency may be allotted it; null elsewhere. */
  levels: { level: string; name: string; allowed: boolean }[] | null;
  states: string[];
  nicSectors: ProfileNicSector[];
  sectorActivity: string | null;
  purchaseOrders: { level: string; name: string; cases: number; used: number; inProgress: number; left: number; state: string }[];
}

/** GET api/staff/profile/me: the signed-in staff user's own account (contacts in full: a signed-in screen). */
export interface StaffProfile {
  userId: string;
  userName: string;
  roleId: number;
  portal: string;
  isActive: boolean;
  email: string | null;
  mobileNo: string | null;
  panNo: string | null;
  spocName: string | null;
  address: string | null;
  pincode: string | null;
  createdOn: string | null;
  previousSignIn: string | null;
  actingUserId: string | null;
  actingUserName: string | null;
  /** A sub-user (operation admin): the account it works for (2026-12-05). */
  ownerUserId?: string | null;
  ownerUserName?: string | null;
  organisation: ProfileOrganisation | null;
  assessor: AssessorScopeView | null;
  agency: AgencyScopeView | null;
}

/** RoleId 3 (assessor, consultant), 4 (site assessor) and 33 (Consultancy's technical expert): they have an organisation. */
export const ASSESSOR_ROLE_IDS = [3, 4, 33];

/** The sub-roles of the sign-in (DesktopVerification, SiteVerification, FinancialVerification) as people say them. */
export function subRoleNames(user: Pick<CurrentUser, 'subRoles'> & Partial<Pick<CurrentUser, 'roleId'>> | null | undefined): string[] {
  // 2026-12-06 (Consultancy Master Admin audit): the verification types are an agency's and an assessor's only. A Master Admin's
  // account row may have the flags set too, which showed "Master Admin · Desktop verification, Site verification, Financial
  // verification" in the header and on My profile.
  if (user?.roleId != null && user.roleId !== 2 && !ASSESSOR_ROLE_IDS.includes(user.roleId)) return [];
  const names: Record<string, () => string> = {
    DesktopVerification: () => t('staff.profile.subRole.desktop', 'Desktop verification'),
    SiteVerification: () => t('staff.profile.subRole.site', 'Site verification'),
    FinancialVerification: () => t('staff.profile.subRole.financial', 'Financial verification'),
  };
  return (user?.subRoles ?? []).filter((s) => s in names).map((s) => names[s]());
}

/**
 * 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): the profile of the signed-in staff user,
 * read once per sign-in (the account menu's header and the My profile page share it).
 */
@Injectable({ providedIn: 'root' })
export class StaffProfileData {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private cached: { key: string; value: Promise<StaffProfile> } | null = null;

  /** The profile; again from the server when asked (Refresh) or when another user signed in. */
  load(force = false): Promise<StaffProfile> {
    const u = this.auth.currentUser();
    const key = `${u?.userId ?? ''}|${u?.roleId ?? ''}|${u?.actingUserId ?? ''}`;
    if (force || !this.cached || this.cached.key !== key) {
      const value = firstValueFrom(this.http.get<StaffProfile>('/api/staff/profile/me'));
      this.cached = { key, value };
      value.catch(() => {
        if (this.cached?.value === value) this.cached = null;
      });
    }
    return this.cached.value;
  }
}
