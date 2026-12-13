import { Leg, Plan, StopRef } from './schema'

/** [lat, lon], the order Leaflet uses. Plans have [lon, lat], like GeoJSON. */
export type LatLon = [number, number]

export interface MapMarker {
  position: LatLon
  label: string // "S" for the start, then 1, 2, 3...; "S/3" when the plan comes back to a place
  names: string[]
}

export interface MapLine {
  points: LatLon[]
  color: string
  dashed: boolean // a straight line between two places, not the path really taken
}

const COLORS: Record<Leg['mode'], string> = { transit: '#2563eb', drive: '#16a34a', walk: '#ea580c' }

/** The places of a plan, in the order it visits them. */
export function getMapMarkers(plan: Plan): MapMarker[] {
  const markers: MapMarker[] = []
  const places = plan.legs.length > 0 ? [plan.legs[0].from, ...plan.legs.map(leg => leg.to)] : []
  places.forEach((place, index) => {
    const position = toLatLon(place)
    if (!position) return

    const label = index === 0 ? 'S' : String(index)
    const same = markers.find(marker => marker.position[0] === position[0] && marker.position[1] === position[1])
    if (same) {
      same.label += `/${label}`
      if (!same.names.includes(place.name)) same.names.push(place.name)
    } else {
      markers.push({ position, label, names: [place.name] })
    }
  })
  return markers
}

/** TTC rides along their real route, everything else as dashed straight lines. */
export function getMapLines(plan: Plan): MapLine[] {
  return plan.legs.flatMap(leg =>
    (leg.steps ?? [leg]).flatMap(part => {
      const ride = 'route' in part ? part.route : undefined
      const hasPath = 'geometry' in part && part.geometry !== undefined && part.geometry.length > 1
      const points = hasPath
        ? part.geometry!.map(([lon, lat]): LatLon => [lat, lon])
        : [toLatLon(part.from), toLatLon(part.to)].filter((point): point is LatLon => point !== null)
      return points.length > 1 ? [{ points, color: ride?.color ?? COLORS[part.mode], dashed: !hasPath }] : []
    })
  )
}

function toLatLon({ lat, lon }: StopRef): LatLon | null {
  return typeof lat === 'number' && typeof lon === 'number' ? [lat, lon] : null
}
