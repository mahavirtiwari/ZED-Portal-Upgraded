import { Injectable } from '@angular/core';
import { DefaultUrlSerializer, UrlTree } from '@angular/router';

/**
 * 2026-12-15 (the user: "The list is for consultant, but the url is showing assessor ... in handholding module, please replace
 * assessment agency with Consultant organization and Assessors with Consultants"): on the Consultancy portal the address bar
 * shows /staff/users/consultant-organisations, /staff/users/consultants and /staff/users/my-consultants. The screens keep their
 * shared routes (agencies, assessors, my-assessors), so every link, menu, guard and sub-user screen permission stays as it is;
 * an old address (an e-mail, a bookmark) still opens and then shows the new name.
 */
const TO_SCREEN: [RegExp, string][] = [
  [/^\/staff\/users\/consultant-organisations(?=[/?#;]|$)/, '/staff/users/agencies'],
  [/^\/staff\/users\/my-consultants(?=[/?#;]|$)/, '/staff/users/my-assessors'],
  [/^\/staff\/users\/consultants(?=[/?#;]|$)/, '/staff/users/assessors'],
];
const TO_ADDRESS: [RegExp, string][] = [
  [/^\/staff\/users\/agencies(?=[/?#;]|$)/, '/staff/users/consultant-organisations'],
  [/^\/staff\/users\/my-assessors(?=[/?#;]|$)/, '/staff/users/my-consultants'],
  [/^\/staff\/users\/assessors(?=[/?#;]|$)/, '/staff/users/consultants'],
];

const swap = (url: string, rules: [RegExp, string][]): string => {
  for (const [from, to] of rules) if (from.test(url)) return url.replace(from, to);
  return url;
};

/** The screen path of a consultancy address ("/staff/users/consultants/X" → "/staff/users/assessors/X"); others unchanged. */
export const consultancyScreenUrl = (url: string): string => swap(url, TO_SCREEN);
/** The consultancy address of a screen path ("/staff/users/agencies" → "/staff/users/consultant-organisations"). */
export const consultancyAddress = (url: string): string => swap(url, TO_ADDRESS);

@Injectable()
export class ConsultancyUrlSerializer extends DefaultUrlSerializer {
  override parse(url: string): UrlTree {
    return super.parse(consultancyScreenUrl(url));
  }

  override serialize(tree: UrlTree): string {
    return consultancyAddress(super.serialize(tree));
  }
}
