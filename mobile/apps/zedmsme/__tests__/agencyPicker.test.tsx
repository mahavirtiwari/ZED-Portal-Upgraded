import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { MsmeAppProvider } from '../src/app/context';
import type { MsmeApp } from '../src/app/MsmeApp';
import { AgencyPicker, initialsOf } from '../src/components/AgencyPicker';
import type { FacilitatorAgency } from '../src/api';
import { FakeServer, makeApp } from './helpers/harness';

/** 2026-12-20 (approved design): the assessment agency list of the "Before you submit" card on Documents Upload. */

type Props = React.ComponentProps<typeof AgencyPicker>;

function render(app: MsmeApp, props: Partial<Props>) {
  const all: Props = { agencies: null, selected: null, onSelect: () => undefined, loading: false, error: null, onRetry: () => undefined, ...props };
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <MsmeAppProvider app={app}>
        <AgencyPicker {...all} />
      </MsmeAppProvider>,
    );
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

/** The words of nested Text children, as shown. */
function plainOf(children: unknown): string {
  if (children == null || typeof children === 'boolean') return '';
  if (typeof children === 'string' || typeof children === 'number') return String(children);
  if (Array.isArray(children)) return children.map(plainOf).join('');
  return plainOf((children as { props?: { children?: unknown } }).props?.children);
}

const agencies: FacilitatorAgency[] = [
  { userId: 'ZEDV4AG01', userName: 'ASSESSMENT AGENCY' },
  { userId: 'ZEDAA0081', userName: 'QCI' },
  { userId: 'ZEDAA0083', userName: 'A very long agency name that has to wrap onto a second line on a small phone' },
];

describe('AgencyPicker', () => {
  it('initials: two words give two letters, one word one', () => {
    expect(initialsOf('ASSESSMENT AGENCY')).toBe('AA');
    expect(initialsOf('QCI')).toBe('Q');
    expect(initialsOf('wtc agency pvt ltd')).toBe('WA');
    expect(initialsOf('  ')).toBe('');
  });

  it('shows the count, the rows with initials and code chips, and the chosen agency line', async () => {
    const { app } = await makeApp(new FakeServer());
    const onSelect = jest.fn();
    const r = render(app, { agencies, onSelect });
    expect(texts(r)).toEqual(expect.arrayContaining(['*', '3 agencies', 'AA', 'ASSESSMENT AGENCY', 'ZEDV4AG01', 'Q', 'QCI']));
    // Long names wrap: never cut with numberOfLines.
    const longName = r.root.findAll(n => (n.type as unknown) === 'Text' && String(n.props.children).startsWith('A very long agency'))[0]!;
    expect(longName.props.numberOfLines).toBeUndefined();
    expect(byTestId(r, 'agency-chosen')).toHaveLength(0);
    await act(async () => r.root.findAll(n => n.props.testID === 'agency-ZEDAA0081' && typeof n.props.onPress === 'function')[0]!.props.onPress());
    expect(onSelect).toHaveBeenCalledWith('ZEDAA0081');

    act(() =>
      r.update(
        <MsmeAppProvider app={app}>
          <AgencyPicker agencies={agencies} selected="ZEDAA0081" onSelect={onSelect} loading={false} error={null} onRetry={() => undefined} />
        </MsmeAppProvider>,
      ),
    );
    const row = r.root.findAll(n => n.props.testID === 'agency-ZEDAA0081' && n.props.accessibilityRole === 'radio')[0]!;
    expect(row.props.accessibilityState).toMatchObject({ selected: true });
    const line = byTestId(r, 'agency-chosen')[0]!;
    const outer = line.findAll(n => (n.type as unknown) === 'Text' && Array.isArray(n.props.children))[0]!;
    expect(plainOf(outer.props.children)).toBe('Your application will go to QCI (ZEDAA0081).');
    // The name is bold.
    expect(line.findAll(n => (n.type as unknown) === 'Text' && n.props.children === 'QCI').length).toBeGreaterThan(0);
  });

  it('one agency: "1 agency"; the search filters by name or code and says when nothing matches', async () => {
    const { app } = await makeApp(new FakeServer());
    const r = render(app, { agencies: [agencies[1]!] });
    expect(texts(r)).toContain('1 agency');
    expect(r.root.findAll(n => n.props.testID === 'agency-search' && typeof n.props.onChangeText === 'function')[0]!.props.placeholder).toBe('Search by name or code');
    await act(async () => r.root.findAll(n => n.props.testID === 'agency-search' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('zedaa0081'));
    expect(byTestId(r, 'agency-ZEDAA0081').length).toBeGreaterThan(0);
    await act(async () => r.root.findAll(n => n.props.testID === 'agency-search' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('nothing'));
    expect(texts(r)).toContain('No agency matches the search.');
  });

  it('keeps the loading, error with retry and empty messages', async () => {
    const { app } = await makeApp(new FakeServer());
    expect(texts(render(app, { loading: true }))).toContain('Loading the agencies…');
    const onRetry = jest.fn();
    const failed = render(app, { error: 'The agencies could not be loaded.', onRetry });
    expect(texts(failed)).toContain('The agencies could not be loaded. Tap to try again.');
    await act(async () => failed.root.findAll(n => n.props.testID === 'agency-retry' && typeof n.props.onPress === 'function')[0]!.props.onPress());
    expect(onRetry).toHaveBeenCalled();
    expect(texts(render(app, { agencies: [] }))).toContain('No agency can take this application now.');
  });
});
