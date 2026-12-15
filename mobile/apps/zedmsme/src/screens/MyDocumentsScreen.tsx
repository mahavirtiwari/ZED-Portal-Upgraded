import React, { useCallback, useEffect, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { colors, dimens, errorOf, Icon, isSuccess, ScreenFrame, textStyles, useNavigation, useUi } from '@zed/shared';
import type { DocumentsResponse, GuidelineDocument } from '../api';
import { icons } from '../assets/icons';
import { useOpenDrawer } from '../app/AppDrawer';
import { useMsme } from '../app/context';
import { openDocument } from '../components/documents';
import { levelDisplayName } from '../levels';
import { isLegacyLevel, sameLevel } from '../models';

/** The certificate rows of My Documents, in order, each shown only when its link is there. */
const CERTIFICATES: [string, string][] = [
  ['Pledge', 'Pledge Certificate'],
  ['Bronze', 'Bronze Certificate'],
  ['Silver', 'Silver Certificate'],
  ['Gold', 'Gold Certificate'],
  ['ZEDX', 'ZED-X Certificate'],
];

/** The certificates row's columns that are not a level's certificate. */
const NOT_LEVELS = new Set(['zedid', 'msmeid', 'id']);

/**
 * The listed paths the portal cannot serve (Msme/AppDocumentsMissing). When it cannot be asked (an older portal, no network) nothing
 * is hidden and a tap says what is wrong, as before.
 */
async function missingOf(app: ReturnType<typeof useMsme>, r: DocumentsResponse): Promise<ReadonlySet<string>> {
  const paths = [
    ...(r.Guidelines ?? []).map(g => g.DocumentPath?.trim() ?? ''),
    ...Object.entries(r.Certificates?.[0] ?? {}).filter(([k]) => k !== 'Pledge').map(([, v]) => (typeof v === 'string' ? v.trim() : '')),
  ].filter(Boolean);
  if (paths.length === 0) return new Set();
  try {
    const m = await app.api.getMissingDocuments(paths);
    return new Set(isSuccess(m) ? (m.Missing ?? []) : []);
  } catch {
    return new Set();
  }
}

/** MyDocumentsActivity: the guidelines and the unit's certificates (GetMyDocuments); payment receipts are not listed. */
export function MyDocumentsScreen() {
  const app = useMsme();
  const ui = useUi();
  const nav = useNavigation();
  const openDrawer = useOpenDrawer('documents');
  const [answer, setAnswer] = useState<DocumentsResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [missing, setMissing] = useState<ReadonlySet<string>>(new Set());

  const load = useCallback(async () => {
    const zedId = app.user?.MsmeDetails?.ZedId ?? app.loginId;
    if (!zedId) return;
    setError(null);
    try {
      const r = await app.api.getMyDocuments(zedId);
      // The old service answered the lists without a status; a status other than "1" is an error only when set.
      if (r.status != null && !isSuccess(r)) setError(errorOf(r));
      setAnswer(r);
      // Asked after the list is shown, so a slow or older portal never holds it up.
      missingOf(app, r).then(setMissing);
    } catch (e) {
      setError(e instanceof Error && e.message ? e.message : 'Unknown Error Occurred');
      setAnswer({ status: '0' });
    }
  }, [app]);

  useEffect(() => {
    load();
  }, [load]);

  // 2026-12-15 (the user): a file the portal does not have is not listed (as on the web), so no row fails when tapped.
  const guidelines = [...(answer?.Guidelines ?? [])]
    .filter(g => !missing.has(g.DocumentPath?.trim() ?? ''))
    .sort((a, b) => Number(a.OrderNo ?? 0) - Number(b.OrderNo ?? 0));
  const certificates = answer?.Certificates?.[0] ?? null;
  const shown = (key: string) => {
    const path = certificates?.[key]?.trim?.();
    return !!path && (key === 'Pledge' || !missing.has(path));
  };
  // 2026-11-08 (generic levels): then the certificate of every level the Admin added (its code's column), with its name.
  const certificateRows: [string, string][] = [
    ...CERTIFICATES.filter(([key]) => shown(key)),
    // 2026-12-15: the row's own columns (ZedId: the unit's ZED ID, shown as "ZedId Certificate" before) are not levels.
    ...Object.keys(certificates ?? {})
      .filter(key => !NOT_LEVELS.has(key.toLowerCase()) && !CERTIFICATES.some(([fixed]) => sameLevel(String(fixed), key)) && !isLegacyLevel(key) && shown(key))
      .map((key): [string, string] => [key, `${levelDisplayName(key, app.levels, app.user?.MsmeDetails?.msmeStatus)} Certificate`]),
  ];

  return (
    <ScreenFrame title="My Documents" onMenu={openDrawer} backBar={{ zedId: app.user?.MsmeDetails?.ZedId, onBack: () => nav.pop() }} testID="my-documents">
      {answer == null ? (
        <ActivityIndicator style={{ marginTop: dimens.padding4 }} color={colors.appColor} />
      ) : (
        <ScrollView contentContainerStyle={styles.page}>
          {error ? (
            <Pressable onPress={load} testID="documents-retry">
              <Text style={styles.error}>{error} (tap to try again)</Text>
            </Pressable>
          ) : null}
          {guidelines.length > 0 ? (
            <View>
              <Text style={styles.heading}>Guidelines</Text>
              {guidelines.map((g: GuidelineDocument, i) => (
                <DocumentRow
                  key={`g-${i}`}
                  icon={icons.ic_doc_guidelines}
                  name={g.DocumentName ?? ''}
                  disabled={!g.DocumentPath?.trim()}
                  onPress={() => openDocument(app, ui, g.DocumentPath!.trim(), g.DocumentName ?? 'Document')}
                  testID={`guideline-${i}`}
                />
              ))}
            </View>
          ) : null}
          {certificateRows.length > 0 ? (
            <View>
              <Text style={styles.heading}>Certificates</Text>
              {certificateRows.map(([key, name]) => (
                <DocumentRow
                  key={key}
                  icon={icons.ic_doc_certificates}
                  name={name}
                  onPress={() => openDocument(app, ui, key === 'Pledge' ? 'pledge' : certificates![key]!.trim(), name)}
                  testID={`certificate-${key}`}
                />
              ))}
            </View>
          ) : null}
          {!error && guidelines.length === 0 && certificateRows.length === 0 ? <Text style={styles.empty}>No documents yet.</Text> : null}
        </ScrollView>
      )}
    </ScreenFrame>
  );
}

function DocumentRow({
  icon,
  name,
  disabled,
  onPress,
  testID,
}: {
  icon: (typeof icons)[keyof typeof icons];
  name: string;
  disabled?: boolean;
  onPress: () => void;
  testID: string;
}) {
  return (
    <Pressable style={[styles.row, disabled && { opacity: 0.4 }]} onPress={onPress} disabled={disabled} testID={testID}>
      <Icon icon={icon} />
      <Text style={styles.name}>{name}</Text>
      <Icon icon={icons.ic_doc_download} />
    </Pressable>
  );
}

const styles = StyleSheet.create({
  page: { padding: dimens.padding2, backgroundColor: colors.white, flexGrow: 1 },
  // @style/TextSubheading
  heading: { ...textStyles.subheading, marginTop: dimens.padding2 },
  // layout_clickable_option: the grey_2 box
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    margin: dimens.padding2,
    padding: dimens.padding2,
    backgroundColor: colors.lightGrey2,
    borderRadius: 5,
  },
  name: { flex: 1, marginHorizontal: dimens.padding2, color: colors.black, fontSize: dimens.textSize },
  error: { color: colors.error, padding: dimens.padding2 },
  empty: { color: colors.labelColor, padding: dimens.padding3, textAlign: 'center' },
});
