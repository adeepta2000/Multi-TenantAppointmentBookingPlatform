import { useMemo } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useSession } from '@/lib/auth/session'
import { currencySymbol, formatDate, formatMoney, formatTime, todayIn, weekDays } from '@/lib/format'
import { settingsQuery } from '@/lib/queries'

/** The business's conventions, for display. Only inside <SetupArea>, which loads the settings first. */
export function useBusiness() {
  const tenantId = useSession((s) => s.tenant!.id)
  const { data } = useQuery(settingsQuery(tenantId))
  if (!data) throw new Error('useBusiness needs a <SetupArea> above it.')

  return useMemo(() => {
    const today = todayIn(data.timeZoneId)
    return {
      tenantId,
      settings: data,
      today,
      days: weekDays(data.weekStartsOn),
      symbol: currencySymbol(data.currencyCode, data.locale),
      money: (amount: number) => formatMoney(amount, data.currencyCode, data.locale),
      time: (time: string) => formatTime(time, data.timeFormat),
      date: (date: string, options?: { weekday?: boolean }) => formatDate(date, data.dateFormat, today, options),
    }
  }, [data, tenantId])
}

/**
 * A save. Setup data is small and cross-linked (a renamed resource type shows on services, a deactivated
 * location on staff), so a save refreshes everything of this business that is on screen.
 */
export function useSave<TArgs, TResult>(save: (args: TArgs) => Promise<TResult>) {
  const tenantId = useSession((s) => s.tenant!.id)
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: save,
    onSettled: () => queryClient.invalidateQueries({ queryKey: ['tenant', tenantId] }),
  })
}
