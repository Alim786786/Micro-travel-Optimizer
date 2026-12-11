export type TravelMode = 'drive' | 'walk' | 'transit'
export type TravelMatrix = Map<string, Map<string, Map<string, number>>>

const MODES: TravelMode[] = ['drive', 'walk', 'transit']

const SPEED_KMH: Record<TravelMode, number> = {
  drive: 30,
  walk: 5,
  transit: 20,
}

// Real routes are longer than the straight line between two points
const DETOUR_FACTOR = 1.3
const TRANSIT_WAIT_MIN = 5

export function pointKey(point: { lat: number; lon: number }): string {
  return `${point.lat},${point.lon}`
}

export function haversineKm(
  from: { lat: number; lon: number },
  to: { lat: number; lon: number }
): number {
  const R = 6371
  const dLat = (to.lat - from.lat) * Math.PI / 180
  const dLon = (to.lon - from.lon) * Math.PI / 180
  const a =
    Math.sin(dLat / 2) * Math.sin(dLat / 2) +
    Math.cos(from.lat * Math.PI / 180) * Math.cos(to.lat * Math.PI / 180) *
    Math.sin(dLon / 2) * Math.sin(dLon / 2)
  return R * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a))
}

export function estimateTravelMinutes(distanceKm: number, mode: TravelMode): number {
  if (distanceKm === 0) return 0
  const minutes = (distanceKm * DETOUR_FACTOR / SPEED_KMH[mode]) * 60
  return Math.max(1, Math.round(minutes + (mode === 'transit' ? TRANSIT_WAIT_MIN : 0)))
}

/**
 * Build a travel-time matrix from straight-line distances, keyed by "lat,lon".
 * Needs no routing API, so it works without any keys configured.
 */
export function buildStraightLineMatrix(points: { lat: number; lon: number }[]): TravelMatrix {
  const matrix: TravelMatrix = new Map()

  for (const from of points) {
    const fromKey = pointKey(from)
    if (!matrix.has(fromKey)) matrix.set(fromKey, new Map())

    for (const to of points) {
      const toKey = pointKey(to)
      const distanceKm = haversineKm(from, to)
      const byMode = new Map<string, number>()
      for (const mode of MODES) {
        byMode.set(mode, estimateTravelMinutes(distanceKm, mode))
      }
      matrix.get(fromKey)!.set(toKey, byMode)
    }
  }

  return matrix
}
