import React from 'react';
import { Pressable, StyleSheet, Text, View } from 'react-native';
import Svg, { Path } from 'react-native-svg';
import { useBrandTheme } from '../../branding/AppBrandingContext';
import { useUi } from '../UiHost';

/** The app's own colours of the list (ZED MSME teal, ZED SA orange); the Admin's theme colours the "Add product" button. */
export type ProductListLook = { button: string; edit: string; editBackground: string; text: string; border: string };

export type ProductListTexts = { add: string; edit: string; delete: string; deleteTitle: string; deleteMessage: string; yes: string; no: string; unnamed: string };

const DELETE = '#A62A22';
const DELETE_BACKGROUND = '#FBE4E2';
const ERROR = '#A11D16';

const stroke = (color: string) => ({ fill: 'none', stroke: color, strokeWidth: 2, strokeLinecap: 'round' as const, strokeLinejoin: 'round' as const });

/**
 * 2026-12-29 (approved design product-details-design.html): the products of the Basic Information, only the name of each with a
 * pencil and a red bin, and a filled "Add product" button. All details are on the product's own page. What is still missing in a
 * product shows in red under its name.
 */
export function ProductList<T extends { id: string; productName?: string | null }>({
  rows,
  noteOf,
  onAdd,
  onEdit,
  onDelete,
  look,
  texts,
  testID = 'products',
}: {
  rows: readonly T[];
  /** What is missing or wrong in a product, or null. */
  noteOf: (row: T) => string | null;
  onAdd: () => void;
  onEdit: (row: T) => void;
  onDelete: (row: T) => void;
  look: ProductListLook;
  texts: ProductListTexts;
  testID?: string;
}) {
  const ui = useUi();
  const theme = useBrandTheme();
  return (
    <View testID={testID}>
      {rows.map((row, index) => {
        const note = noteOf(row);
        const name = row.productName?.trim() || texts.unnamed;
        return (
          <View key={row.id} style={[styles.row, { borderColor: note ? ERROR : look.border }]} testID={`${testID}-row-${index}`}>
            <View style={styles.texts}>
              <Text style={[styles.name, { color: look.text }]} testID={`${testID}-name-${index}`}>
                {name}
              </Text>
              {note ? (
                <Text style={styles.note} testID={`${testID}-note-${index}`}>
                  {note}
                </Text>
              ) : null}
            </View>
            <Pressable
              style={({ pressed }) => [styles.icon, { backgroundColor: look.editBackground }, pressed && styles.pressed]}
              onPress={() => onEdit(row)}
              accessibilityRole="button"
              accessibilityLabel={`${texts.edit}: ${name}`}
              testID={`${testID}-edit-${index}`}>
              <Svg width={21} height={21} viewBox="0 0 24 24">
                <Path d="M12 20h9" {...stroke(look.edit)} />
                <Path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z" {...stroke(look.edit)} />
              </Svg>
            </Pressable>
            <Pressable
              style={({ pressed }) => [styles.icon, styles.bin, pressed && styles.pressed]}
              onPress={() =>
                ui.alert(texts.deleteTitle, texts.deleteMessage, [{ text: texts.yes, onPress: () => onDelete(row) }, { text: texts.no }])
              }
              accessibilityRole="button"
              accessibilityLabel={`${texts.delete}: ${name}`}
              testID={`${testID}-delete-${index}`}>
              <Svg width={21} height={21} viewBox="0 0 24 24">
                <Path d="M3 6h18" {...stroke(DELETE)} />
                <Path d="M8 6V4h8v2" {...stroke(DELETE)} />
                <Path d="M19 6l-1 14H6L5 6" {...stroke(DELETE)} />
                <Path d="M10 11v5M14 11v5" {...stroke(DELETE)} />
              </Svg>
            </Pressable>
          </View>
        );
      })}
      <Pressable
        style={({ pressed }) => [styles.add, { backgroundColor: theme?.mid ?? look.button }, pressed && styles.pressed]}
        onPress={onAdd}
        accessibilityRole="button"
        testID={`${testID}-add`}>
        <Text style={styles.addText}>{`+ ${texts.add}`}</Text>
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: 'row', alignItems: 'center', gap: 8, borderWidth: 1, borderRadius: 10, padding: 8, paddingLeft: 12, marginBottom: 8, backgroundColor: '#FFFFFF' },
  texts: { flex: 1, minWidth: 0 },
  name: { fontSize: 14, fontWeight: '600', lineHeight: 19 },
  note: { fontSize: 12, fontWeight: '600', color: ERROR, marginTop: 3 },
  icon: { width: 42, height: 42, borderRadius: 10, alignItems: 'center', justifyContent: 'center' },
  bin: { backgroundColor: DELETE_BACKGROUND },
  add: { minHeight: 44, borderRadius: 10, alignItems: 'center', justifyContent: 'center', marginTop: 2, marginBottom: 10 },
  addText: { fontSize: 14, fontWeight: '700', color: '#FFFFFF' },
  pressed: { opacity: 0.85 },
});
