import { Leg, Step, StopRef } from './schema'

/** 75 -> "1h 15m" */
export function formatDuration(minutes: number): string {
  const hours = Math.floor(minutes / 60)
  const mins = minutes % 60
  return hours > 0 ? `${hours}h ${mins}m` : `${mins}m`
}

/** 3.3 -> "$3.30" */
export function formatCost(dollars: number): string {
  return dollars === 0 ? 'Free' : `$${dollars.toFixed(2)}`
}

/** "2026-12-16" -> "Wednesday, December 16, 2026" */
export function formatDate(date: string): string {
  // Noon UTC, so that it's the same day whatever the time zone
  return new Intl.DateTimeFormat('en-CA', { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(`${date}T12:00:00Z`))
}

/** How current a ride's departure time is, such as "3 min late". Null when there is nothing to say. */
export function formatTiming({ timing, delay_min = 0 }: Step): { isLive: boolean; text: string } | null {
  const delay = delay_min === 0 ? 'on time' : `${Math.abs(delay_min)} min ${delay_min > 0 ? 'late' : 'early'}`
  if (timing === 'live') return { isLive: true, text: delay }
  return timing === 'scheduled' && delay_min !== 0 ? { isLive: false, text: `about ${delay}` } : null
}

/**
 * Opens a ride in Uber with the pickup and drop-off filled in, or null for a leg that isn't driven. Uber finds the
 * addresses from the coordinates alone and needs no account or client ID for it (tried on 2026-12-13).
 */
export function getUberLink(leg: Leg): string | null {
  const pickup = toUberPlace(leg.from)
  const drop = toUberPlace(leg.to)
  if (leg.mode !== 'drive' || !pickup || !drop) return null

  return `https://m.uber.com/looking?${new URLSearchParams({ pickup, 'drop[0]': drop })}`
}

function toUberPlace({ lat, lon }: StopRef): string | null {
  return typeof lat === 'number' && typeof lon === 'number' ? JSON.stringify({ latitude: lat, longitude: lon }) : null
}
