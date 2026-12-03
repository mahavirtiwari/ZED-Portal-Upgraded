/**
 * 2026-12-03 (the owner: "restrict evidence Name maximum by 100 character everywhere including all mobile app. Only for
 * evidence name (picture captured name)"): the name typed for a captured picture (an evidence name, a site tour photo's
 * remark, the Bronze surveillance site tour photo name) is at most 100 characters. The servers refuse a longer one
 * (Zed.Core.Assessment.EvidenceNames).
 */
export const EVIDENCE_NAME_MAX = 100;

/** Whether a typed name, trimmed, is longer than {@link EVIDENCE_NAME_MAX}. */
export const evidenceNameTooLong = (name: string | null | undefined): boolean => (name ?? '').trim().length > EVIDENCE_NAME_MAX;

/** A name filled in for the user (an Admin-listed evidence name): cut to {@link EVIDENCE_NAME_MAX}, so it can be saved. */
export const fitEvidenceName = (name: string | null | undefined): string => (name ?? '').slice(0, EVIDENCE_NAME_MAX);

/**
 * 2026-12-03 (the owner: "show lat lon in single line on each picture"): a photo's coordinates on one line, 5 decimals
 * ("28.56858, 77.21986"); null when either is missing, not a number, or 0 (no fix).
 */
export function photoCoordinates(latitude: string | number | null | undefined, longitude: string | number | null | undefined): string | null {
  const lat = Number(latitude);
  const lng = Number(longitude);
  if (latitude == null || longitude == null || `${latitude}`.trim() === '' || `${longitude}`.trim() === '') return null;
  if (!Number.isFinite(lat) || !Number.isFinite(lng) || (lat === 0 && lng === 0)) return null;
  return `${lat.toFixed(5)}, ${lng.toFixed(5)}`;
}
