import { describe, expect, it } from 'vitest';
import { addDays, createClock, isDate, weekStart } from '../time';

describe('clinic time', () => {
  const clock = createClock('Asia/Dhaka');

  it('places a moment on the clinic day, not the UTC day', () => {
    // 19:30 UTC is already 01:30 of the next day in Dhaka.
    expect(clock.dateOf('2026-12-31T19:30:00Z')).toBe('2027-01-01');
    expect(clock.minutesOf('2026-12-31T19:30:00Z')).toBe(90);
    expect(clock.minutesOf('2026-12-31T18:00:00Z')).toBe(0);
  });

  it('starts the week on Saturday', () => {
    expect(weekStart('2026-12-26')).toBe('2026-12-26'); // Saturday
    expect(weekStart('2027-01-01')).toBe('2026-12-26'); // Friday
  });

  it('counts days across a month and refuses broken dates', () => {
    expect(addDays('2028-02-28', 2)).toBe('2028-03-01');
    expect(isDate('2026-13-45')).toBe(false);
    expect(isDate(null)).toBe(false);
  });
});
