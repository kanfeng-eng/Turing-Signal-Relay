import { createContext, useCallback, useContext, useEffect, useMemo, useRef } from 'react'
import type { ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ApiError, currentSession, logout } from './api'
import type { Session } from './api'

const sessionQuery = ['session'] as const
export function scope(s: Session) {
  return ['account', s.username, s.teamId, s.isJudge] as const
}
type AuthValue = {
  data: Session | null | undefined; pending: boolean; error: unknown
  retry: () => void; set: (value: Session | null) => Promise<void>; signOut: () => Promise<void>
}
const Context = createContext<AuthValue | null>(null)
export function SessionProvider({ children }: { children: ReactNode }) {
  const store = useQueryClient()
  const me = useQuery({ queryKey: sessionQuery, queryFn: ({ signal }) => currentSession(signal) })
  const previous = useRef<string | undefined>(undefined)
  const key = me.data === undefined ? undefined : me.data === null ? '' : JSON.stringify(scope(me.data))
  const purge = useCallback(async () => {
    await store.cancelQueries({ queryKey: ['account'] })
    store.removeQueries({ queryKey: ['account'] })
  }, [store])
  useEffect(() => {
    if (key !== undefined && previous.current !== undefined && previous.current !== key) void purge()
    previous.current = key
  }, [key, purge])
  const set = useCallback(async (value: Session | null) => {
    await store.cancelQueries({ queryKey: sessionQuery })
    await purge()
    previous.current = value === null ? '' : JSON.stringify(scope(value))
    store.setQueryData(sessionQuery, value)
  }, [store, purge])
  const signOut = useCallback(async () => {
    await logout()
    store.clear()
    window.location.replace('/login')
  }, [store])
  const value = useMemo<AuthValue>(() => ({
    data: me.data, pending: me.isPending, error: me.error,
    retry: () => { void me.refetch() }, set, signOut,
  }), [me.data, me.isPending, me.error, me.refetch, set, signOut])
  return <Context.Provider value={value}>{children}</Context.Provider>
}
export function useSession(): AuthValue {
  const value = useContext(Context)
  if (!value) throw new Error('Session provider not mounted')
  return value
}
export function useExpireOnUnauthorized(error: unknown) {
  const { set } = useSession()
  useEffect(() => {
    if (error instanceof ApiError && error.status === 401) void set(null)
  }, [set, error])
}
