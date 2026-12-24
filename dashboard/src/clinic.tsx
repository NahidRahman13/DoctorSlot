import { createContext, useContext, useMemo, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from './api';
import { createClock, type Clock } from './time';
import type { Clinic } from './types';
import { QueryState } from './ui';

const ClinicContext = createContext<{ clinic: Clinic; clock: Clock } | null>(null);

/** Loads the clinic's name and time zone before anything else is drawn. */
export function ClinicProvider({ children }: { children: ReactNode }) {
  const query = useQuery({ queryKey: ['clinic'], queryFn: () => api<Clinic>('clinic'), staleTime: Infinity });
  const value = useMemo(() => query.data && { clinic: query.data, clock: createClock(query.data.timeZone) }, [query.data]);
  return value ? <ClinicContext value={value}>{children}</ClinicContext> : <QueryState query={query} />;
}

export function useClinic() {
  const value = useContext(ClinicContext);
  if (!value) throw new Error('useClinic needs a ClinicProvider above it.');
  return value;
}
