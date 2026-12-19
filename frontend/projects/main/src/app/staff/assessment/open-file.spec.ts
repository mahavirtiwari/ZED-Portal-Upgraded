import { openFileChecked, safeFileUrl } from './open-file';

describe('openFileChecked (2026-12-19, security audit I-10)', () => {
  it('takes web and blob addresses only', () => {
    expect(safeFileUrl('/api/staff/files/1.pdf')).toBe(`${location.origin}/api/staff/files/1.pdf`);
    expect(safeFileUrl('https://cdn.example.org/a.jpg')).toBe('https://cdn.example.org/a.jpg');
    expect(safeFileUrl('blob:https://zed.example/1234')).toBe('blob:https://zed.example/1234');
    expect(safeFileUrl('javascript:alert(1)')).toBeNull();
    expect(safeFileUrl(' JavaScript:alert(1)')).toBeNull();
    expect(safeFileUrl('data:text/html,<script>alert(1)</script>')).toBeNull();
    expect(safeFileUrl(null)).toBeNull();
  });

  it('never opens a tab for another kind of address', async () => {
    const open = vi.spyOn(window, 'open');
    const ev = new MouseEvent('click', { button: 0, cancelable: true });
    expect(await openFileChecked(ev, 'javascript:alert(1)')).toBe('missing');
    expect(ev.defaultPrevented).toBe(true);
    expect(open).not.toHaveBeenCalled();
    open.mockRestore();
  });
});
