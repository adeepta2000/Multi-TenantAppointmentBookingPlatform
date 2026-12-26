import { useMemo, type SelectHTMLAttributes } from 'react'
import { groupedTimeZones } from '@/lib/time-zones'
import { Select } from './form'

/** Every IANA time zone, by region. */
export function TimeZoneSelect({ value, ...rest }: SelectHTMLAttributes<HTMLSelectElement> & { value: string }) {
  const zones = useMemo(() => groupedTimeZones(value), [value])
  return (
    <Select value={value} {...rest}>
      {zones.map(([region, list]) => (
        <optgroup key={region} label={region}>
          {list.map((z) => (
            <option key={z} value={z}>
              {z.replaceAll('_', ' ')}
            </option>
          ))}
        </optgroup>
      ))}
    </Select>
  )
}
