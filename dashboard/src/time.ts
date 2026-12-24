/** Calendar days are plain "yyyy-MM-dd" texts. Noon UTC keeps them on the same day in the arithmetic. */
const noon = (date: string) => new Date(`${date}T12:00:00Z`);

export const addDays = (date: string, days: number) =>
  new Date(noon(date).getTime() + days * 86_400_000).toISOString().slice(0, 10);

/** The clinic's week runs from Saturday to Friday. */
export const weekStart = (date: string) => addDays(date, -((noon(date).getUTCDay() + 1) % 7));

export const dateLabel = (date: string, options: Intl.DateTimeFormatOptions = { weekday: 'long', day: 'numeric', month: 'long' }) =>
  noon(date).toLocaleDateString('en-GB', { timeZone: 'UTC', ...options });

export const isDate = (text: string | null): text is string =>
  text !== null && /^\d{4}-\d{2}-\d{2}$/.test(text) && !Number.isNaN(noon(text).getTime());

/** Shows moments in the clinic's time zone, wherever the computer is. */
export function createClock(timeZone: string) {
  const formatter = (options: Intl.DateTimeFormatOptions) => {
    const format = new Intl.DateTimeFormat('en-GB', { timeZone, ...options });
    return (moment: string) => format.format(new Date(moment));
  };
  const hourAndMinute = formatter({ hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });
  const isoDate = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' });
  return {
    time: formatter({ hour: 'numeric', minute: '2-digit', hour12: true }),
    dayAndTime: formatter({ weekday: 'short', day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: true }),
    longDay: formatter({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }),
    dateOf: (moment: string) => isoDate.format(new Date(moment)),
    today: () => isoDate.format(new Date()),
    /** Minutes since midnight at the clinic. Decides how far down the calendar something is drawn. */
    minutesOf(moment: string) {
      const [hours, minutes] = hourAndMinute(moment).split(':').map(Number);
      return hours * 60 + minutes;
    },
  };
}

export type Clock = ReturnType<typeof createClock>;

const taka = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 0, maximumFractionDigits: 2 });
export const money = (value: number) => `৳${taka.format(value)}`;
