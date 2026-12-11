import { describe, it, expect } from 'vitest'
import { greedyOptimize } from '../optimize/greedy'
import { buildStraightLineMatrix, estimateTravelMinutes, haversineKm } from '../optimize/matrix'
import { planRoute } from '../optimize/plan'
import { parseConstraints } from '../replicate'
import { Constraint, parseTime } from '../schema'
import { GeocodingService } from '../geocoding'

const preferences = { transferPenalty: 5, costWeight: 1, timeWeight: 1, walkToleranceMin: 15 }

describe('straight-line travel matrix', () => {
  it('estimates slower modes as taking longer', () => {
    const km = 2
    expect(estimateTravelMinutes(km, 'drive')).toBeLessThan(estimateTravelMinutes(km, 'transit'))
    expect(estimateTravelMinutes(km, 'transit')).toBeLessThan(estimateTravelMinutes(km, 'walk'))
  })

  it('has zero cost for the same point and at least a minute otherwise', () => {
    expect(estimateTravelMinutes(0, 'walk')).toBe(0)
    expect(estimateTravelMinutes(0.01, 'drive')).toBe(1)
  })

  it('covers every pair of points for every mode', () => {
    const a = { lat: 43.6532, lon: -79.3832 }
    const b = { lat: 43.6789, lon: -79.3456 }
    const matrix = buildStraightLineMatrix([a, b])

    expect(haversineKm(a, b)).toBeGreaterThan(3)
    expect(haversineKm(a, b)).toBeLessThan(5)
    for (const mode of ['drive', 'walk', 'transit']) {
      expect(matrix.get('43.6532,-79.3832')?.get('43.6789,-79.3456')?.get(mode)).toBeGreaterThan(0)
      expect(matrix.get('43.6789,-79.3456')?.get('43.6532,-79.3832')?.get(mode)).toBeGreaterThan(0)
    }
  })
})

describe('greedyOptimize with straight-line matrix', () => {
  const origin = { name: 'Origin', lat: 43.6532, lon: -79.3832 }
  const near = { name: 'Near', lat: 43.6544, lon: -79.3806, service_min: 10 }
  const home = { name: 'Home', lat: 43.6540, lon: -79.3820, service_min: 0, priority: 1, is_final: true }
  const far = { name: 'Far', lat: 43.6789, lon: -79.3456, service_min: 10 }

  it('visits the final stop last even when it is closest', () => {
    const constraints: Constraint = { origin, start_after: '09:00', stops: [home, near, far] }
    const travelMatrix = buildStraightLineMatrix([origin, home, near, far])

    const plan = greedyOptimize({ constraints, travelMatrix, preferences })

    expect(plan.legs).toHaveLength(3)
    expect(plan.legs[2].to.name).toBe('Home')
  })

  it('waits for a time window to open before starting service', () => {
    const constraints: Constraint = {
      origin,
      start_after: '09:00',
      stops: [{ ...near, arrive_window: ['10:00', '10:15'] }, { ...home }],
    }
    const travelMatrix = buildStraightLineMatrix([origin, near, home])

    const plan = greedyOptimize({ constraints, travelMatrix, preferences })

    expect(plan.legs[1].depart_time).toBe('10:10')
  })

  it('flags a missed deadline', () => {
    const constraints: Constraint = { origin, start_after: '09:00', must_end_by: '09:05', stops: [far] }
    const travelMatrix = buildStraightLineMatrix([origin, far])

    const plan = greedyOptimize({ constraints, travelMatrix, preferences })

    expect(plan.feasibility_notes?.[0]).toMatch(/Cannot meet end time of 09:05/)
  })
})

describe('planRoute', () => {
  const noKeyGeocoder = new GeocodingService('')

  it('plans the README example end-to-end without any API keys', async () => {
    const constraints = await parseConstraints(
      'I leave from 285 Yonge St at 2:40 pm, pick up my sister at Jarvis Collegiate around 3:15 (not later than 3:25), then No Frills for 20 minutes, prefer subway, and be home near Donlands by 6.'
    )

    const result = await planRoute(constraints, noKeyGeocoder)
    const { plan } = result

    expect(plan.legs).toHaveLength(3)
    expect(plan.legs[0].from.name).toBe('285 Yonge St')
    expect(new Set(plan.legs.map(leg => leg.to.name))).toEqual(
      new Set(['Jarvis Collegiate', 'No Frills', 'Home near Donlands'])
    )
    expect(plan.legs[2].to.name).toBe('Home near Donlands')
    expect(parseTime(plan.legs[2].arrive_time)).toBeLessThanOrEqual(parseTime('18:00'))
    expect(plan.feasibility_notes).toBeUndefined()

    const toJarvis = plan.legs.findIndex(leg => leg.to.name === 'Jarvis Collegiate')
    expect(parseTime(plan.legs[toJarvis].arrive_time)).toBeLessThanOrEqual(parseTime('15:25'))
    expect(parseTime(plan.legs[toJarvis + 1].depart_time)).toBeGreaterThanOrEqual(parseTime('15:15') + 20)

    for (let i = 1; i < plan.legs.length; i++) {
      expect(parseTime(plan.legs[i].depart_time)).toBeGreaterThanOrEqual(parseTime(plan.legs[i - 1].arrive_time))
    }

    expect(result.alternatives.faster?.legs.every(leg => leg.mode === 'drive')).toBe(true)
    expect(result.alternatives.cheaper?.legs.every(leg => leg.mode === 'transit')).toBe(true)
  })

  it('flags the README example when the deadline is impossible', async () => {
    const constraints = await parseConstraints(
      'I leave from 285 Yonge St at 2:40 pm, pick up my sister at Jarvis Collegiate around 3:15 (not later than 3:25), then No Frills for 20 minutes, prefer subway, and be home near Donlands by 3.'
    )

    const { feasibility_notes } = await planRoute(constraints, noKeyGeocoder)

    expect(constraints.must_end_by).toBe('15:00')
    expect(feasibility_notes?.[0]).toMatch(/Cannot meet end time of 15:00/)
  })
})
