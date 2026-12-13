import { Constraint, PlanWithAlternatives, StopRef } from '../schema'
import { GeocodingService } from '../geocoding'
import { preferenceScorer } from '../scoring'
import { greedyOptimize } from './greedy'
import { buildStraightLineMatrix } from './matrix'

async function withCoordinates<T extends StopRef>(stop: T, geocoder: GeocodingService): Promise<T> {
  if (stop.lat != null && stop.lon != null) return stop
  const result = await geocoder.geocodeWithFallback(stop.address || stop.name)
  return { ...stop, lat: result.lat, lon: result.lon }
}

export async function planRoute(
  constraints: Constraint,
  geocoder = new GeocodingService(process.env.MAPBOX_TOKEN || '')
): Promise<PlanWithAlternatives> {
  const located: Constraint = {
    ...constraints,
    origin: constraints.origin ? await withCoordinates(constraints.origin, geocoder) : constraints.origin,
    stops: await Promise.all(constraints.stops.map(stop => withCoordinates(stop, geocoder))),
  }

  const points = [...(located.origin ? [located.origin] : []), ...located.stops]
    .map(stop => ({ lat: stop.lat!, lon: stop.lon! }))
  const travelMatrix = buildStraightLineMatrix(points)
  const preferences = preferenceScorer.getWeights()

  const plan = greedyOptimize({ constraints: located, travelMatrix, preferences })

  const faster = greedyOptimize({
    constraints: {
      ...located,
      stops: located.stops.map(stop => ({ ...stop, by: stop.by || 'drive' })),
    },
    travelMatrix,
    preferences: { ...preferences, transferPenalty: 2, costWeight: 0.5 },
  })

  const cheaper = greedyOptimize({
    constraints: {
      ...located,
      stops: located.stops.map(stop => ({ ...stop, by: stop.by || 'transit' })),
    },
    travelMatrix,
    preferences: { ...preferences, transferPenalty: 1, costWeight: 2 },
  })

  return {
    plan,
    alternatives: { faster, cheaper },
    feasibility_notes: plan.feasibility_notes,
  }
}
