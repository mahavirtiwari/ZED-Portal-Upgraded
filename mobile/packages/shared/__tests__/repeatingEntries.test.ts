import {
  customFieldsPayload,
  customRowPhotos,
  photosInAnswers,
  rowsForRequest,
  validateForm,
  withoutOwnPhotoFields,
  type FormDefinition,
  type FormField,
} from '../src/forms/appForms';

/** 2026-11-16: the Admin's repeating entries ("Add more") with a photo column. */
const machines: FormField = {
  key: 'cf_machines', label: 'Machines', type: 'rows', required: true, custom: true, section: 'basic', order: 100, maxItems: 2,
  columns: [
    { key: 'c_name', label: 'Machine name', type: 'text', required: true, custom: true, section: 'basic', order: 10 },
    { key: 'c_year', label: 'Year', type: 'number', required: false, custom: true, section: 'basic', order: 20 },
    { key: 'c_photo', label: 'Photo', type: 'photo', required: false, custom: true, section: 'basic', order: 30, maxItems: 2 },
  ],
};
const def: FormDefinition = { form: 'msme.basicInfo', name: 'Basic Information', numbered: false, sections: [{ key: 'basic', label: 'Basic' }], fields: [machines], version: 'v1' };
const photo = (id: string) => ({ photoId: id, photoPath: `/p/${id}.jpg`, name: id });

describe('repeating entries of the Admin', () => {
  const entries = [{ c_name: ' Press ', c_year: '2019', c_photo: [photo('p1'), photo('p2')] }, { c_name: 'Lathe' }, {}];

  it('sends each entry with its photo ids and numbers', () => {
    expect(rowsForRequest(machines, entries)).toEqual([{ c_name: 'Press', c_year: 2019, c_photo: ['p1', 'p2'] }, { c_name: 'Lathe' }]);
    expect(customFieldsPayload(def, { cf_machines: entries }, () => undefined)).toEqual({ cf_machines: [{ c_name: 'Press', c_year: 2019, c_photo: ['p1', 'p2'] }, { c_name: 'Lathe' }] });
    expect(customFieldsPayload(def, { cf_machines: [] }, () => undefined)).toEqual({ cf_machines: null });
  });

  it('finds the photos to upload, with or without the form', () => {
    expect(customRowPhotos(def, { cf_machines: entries }, () => undefined).map(p => p.photoId)).toEqual(['p1', 'p2']);
    expect(photosInAnswers({ cf_machines: entries, cf_notes: 'text' }).map(p => p.photoId)).toEqual(['p1', 'p2']);
    expect(photosInAnswers(null)).toEqual([]);
  });

  it('asks for the required columns of every entry and at least one entry', () => {
    expect(validateForm(def, () => [{ c_year: '2019' }]).get('cf_machines')).toBe('Please fill in Machine name for every entry of Machines.');
    expect(validateForm(def, () => []).size).toBe(1);
    expect(validateForm(def, () => [{ c_name: 'Press' }]).size).toBe(0);
  });
});

/** 2026-12-09: a top-level photo field of the Admin's own (1-5 photos, optional `when`). */
describe('own photo fields of the Admin', () => {
  const gate: FormField = { key: 'cf_gate', label: 'Gate photos', type: 'photo', required: true, custom: true, section: 'basic', order: 200, maxItems: 2 };
  const shed: FormField = {
    key: 'cf_shed', label: 'Shed photo', type: 'photo', required: false, custom: true, section: 'basic', order: 300, when: { field: 'cf_has_shed', equals: 'Yes' },
  };
  const hasShed: FormField = { key: 'cf_has_shed', label: 'Shed?', type: 'yesno', required: false, custom: true, section: 'basic', order: 250 };
  const form: FormDefinition = { ...def, fields: [machines, gate, hasShed, shed] };
  const entries = [{ c_name: 'Press', c_photo: [photo('p1')] }];

  it('sends the field as its photo ids, unanswered as null', () => {
    const answers = { cf_machines: entries, cf_gate: [photo('g1'), photo('g2')], cf_has_shed: 'Yes', cf_shed: [photo('s1')] };
    const valueOf = (k: string) => (answers as Record<string, unknown>)[k];
    expect(customFieldsPayload(form, answers, valueOf)).toEqual({
      cf_machines: [{ c_name: 'Press', c_photo: ['p1'] }],
      cf_gate: ['g1', 'g2'],
      cf_has_shed: 'Yes',
      cf_shed: ['s1'],
    });
    expect(customFieldsPayload(form, { cf_gate: [], cf_has_shed: 'No', cf_shed: [photo('s1')] }, k => (k === 'cf_has_shed' ? 'No' : undefined))).toEqual({
      cf_machines: null,
      cf_gate: null,
      cf_has_shed: 'No',
    });
    expect(customFieldsPayload(form, { cf_gate: [{ name: 'no id' }] }, () => undefined).cf_gate).toBeNull();
  });

  it('uploads the photos of shown own photo fields with the entry photos, each once', () => {
    const answers = { cf_machines: entries, cf_gate: [photo('g1'), photo('g2')], cf_shed: [photo('s1')] };
    expect(customRowPhotos(form, answers, k => (k === 'cf_has_shed' ? 'Yes' : undefined)).map(p => p.photoId)).toEqual(['p1', 'g1', 'g2', 's1']);
    expect(customRowPhotos(form, answers, () => undefined).map(p => p.photoId)).toEqual(['p1', 'g1', 'g2']);
    expect(customRowPhotos(form, { cf_gate: [photo('g1'), photo('g1')] }, () => undefined).map(p => p.photoId)).toEqual(['g1']);
  });

  it('finds photos held directly in an answer without the form, without duplicates', () => {
    const answers = { cf_machines: entries, cf_gate: [photo('g1'), photo('g2'), photo('g1')], cf_list: ['a', 'b'], cf_notes: 'text' };
    expect(photosInAnswers(answers).map(p => p.photoId)).toEqual(['p1', 'g1', 'g2']);
  });

  it('checks required and the most photos', () => {
    const answers: Record<string, unknown> = { cf_machines: [{ c_name: 'Press' }] };
    const check = (gatePhotos: unknown) => validateForm(form, f => (f.key === 'cf_gate' ? gatePhotos : answers[f.key])).get('cf_gate');
    expect(check([])).toBe('Required');
    expect(check(undefined)).toBe('Required');
    expect(check([photo('g1'), photo('g2')])).toBeUndefined();
    expect(check([photo('g1'), photo('g2'), photo('g3')])).toBe('Gate photos: at most 2.');
  });

  it('leaves own photo fields out for an app that cannot upload them', () => {
    expect(withoutOwnPhotoFields(form).fields.map(f => f.key)).toEqual(['cf_machines', 'cf_has_shed']);
    expect(withoutOwnPhotoFields(def)).toBe(def);
  });
});
