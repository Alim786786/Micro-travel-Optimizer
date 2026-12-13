import { describe, it, expect } from 'vitest'
import { getMapLines, getMapMarkers } from '../planMap'
import { Leg, Plan } from '../schema'

const A = { name: 'A', lat: 43.65, lon: -79.38 }
const B = { name: 'B', lat: 43.67, lon: -79.36 }
const C = { name: 'C', lat: 43.68, lon: -79.34 }

function leg(from: Leg['from'], to: Leg['to'], more: Partial<Leg> = {}): Leg {
  return { from, to, mode: 'walk', depart_time: '10:00', arrive_time: '10:10', minutes: 10, ...more }
}

function plan(...legs: Leg[]): Plan {
  return { legs, total_minutes: 0 }
}

describe('getMapMarkers', () => {
  it('numbers the stops in the order of the plan', () => {
    const markers = getMapMarkers(plan(leg(A, C), leg(C, B)))

    expect(markers.map(marker => [marker.label, ...marker.names])).toEqual([['S', 'A'], ['1', 'C'], ['2', 'B']])
    expect(markers[0].position).toEqual([43.65, -79.38])
  })

  it('gives a place that is visited twice one marker', () => {
    const markers = getMapMarkers(plan(leg(A, B), leg(B, { ...A, name: 'Home' })))

    expect(markers).toHaveLength(2)
    expect(markers[0]).toMatchObject({ label: 'S/2', names: ['A', 'Home'] })
  })

  it('has no markers for an empty plan or a place without coordinates', () => {
    expect(getMapMarkers(plan())).toEqual([])
    expect(getMapMarkers(plan(leg({ name: 'Nowhere' }, B))).map(marker => marker.label)).toEqual(['1'])
  })
})

describe('getMapLines', () => {
  it('draws walking and driving as dashed straight lines', () => {
    const [walk, drive] = getMapLines(plan(leg(A, B), leg(B, C, { mode: 'drive' })))

    expect(walk).toMatchObject({ points: [[43.65, -79.38], [43.67, -79.36]], dashed: true })
    expect(drive.dashed).toBe(true)
    expect(drive.color).not.toBe(walk.color)
  })

  it("draws a ride along its route in the TTC's colour, and the walks around it", () => {
    const times = { depart_time: '10:00', arrive_time: '10:05' }
    const lines = getMapLines(plan(leg(A, C, {
      mode: 'transit',
      steps: [
        { mode: 'walk', from: A, to: B, ...times },
        {
          mode: 'transit', from: B, to: C, ...times,
          route: { id: '1', type: 1, color: '#D5C82B' },
          geometry: [[-79.36, 43.67], [-79.35, 43.671], [-79.34, 43.68]],
        },
      ],
    })))

    expect(lines).toHaveLength(2)
    expect(lines[0].dashed).toBe(true)
    expect(lines[1]).toEqual({
      points: [[43.67, -79.36], [43.671, -79.35], [43.68, -79.34]],
      color: '#D5C82B',
      dashed: false,
    })
  })

  it('draws transit without a timetable, or a ride without a path, as a dashed line', () => {
    const estimated = getMapLines(plan(leg(A, B, { mode: 'transit', estimated: true })))
    const noPath = getMapLines(plan(leg(A, B, {
      mode: 'transit',
      steps: [{ mode: 'transit', from: A, to: B, depart_time: '10:00', arrive_time: '10:05', route: { id: '1', type: 1 } }],
    })))

    expect(estimated).toEqual([{ points: [[43.65, -79.38], [43.67, -79.36]], color: '#2563eb', dashed: true }])
    expect(noPath).toEqual(estimated)
  })
})
