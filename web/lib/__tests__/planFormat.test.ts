import { describe, it, expect } from 'vitest'
import { formatCost, formatDate, formatDuration, formatTiming, getUberLink } from '../planFormat'
import { Leg, Step } from '../schema'

const ride: Leg = {
  from: { name: 'No Frills', lat: 43.6789, lon: -79.3587 },
  to: { name: 'Home near Donlands', lat: 43.681, lon: -79.3378 },
  mode: 'drive',
  depart_time: '16:15',
  arrive_time: '16:25',
  minutes: 10,
}

describe('plan formatting', () => {
  it('formats durations, costs and dates', () => {
    expect([formatDuration(0), formatDuration(45), formatDuration(75)]).toEqual(['0m', '45m', '1h 15m'])
    expect([formatCost(3.3), formatCost(0)]).toEqual(['$3.30', 'Free'])
    expect(formatDate('2026-12-16')).toBe('Wednesday, December 16, 2026')
  })
})

describe('formatTiming', () => {
  const step: Step = { mode: 'transit', from: ride.from, to: ride.to, depart_time: '16:15', arrive_time: '16:25' }

  it.each([
    ['live', 3, { isLive: true, text: '3 min late' }],
    ['live', -2, { isLive: true, text: '2 min early' }],
    ['live', 0, { isLive: true, text: 'on time' }],
    ['scheduled', 4, { isLive: false, text: 'about 4 min late' }],
    ['scheduled', undefined, null],
    [undefined, undefined, null], // a walk
  ] as const)('describes %s with a delay of %s', (timing, delay_min, expected) => {
    expect(formatTiming({ ...step, timing, delay_min })).toEqual(expected)
  })
})

describe('getUberLink', () => {
  it('has the coordinates of both ends, and nothing else about the plan', () => {
    const link = new URL(getUberLink(ride)!)

    expect(link.origin + link.pathname).toBe('https://m.uber.com/looking')
    expect(Object.fromEntries(link.searchParams)).toEqual({
      pickup: '{"latitude":43.6789,"longitude":-79.3587}',
      'drop[0]': '{"latitude":43.681,"longitude":-79.3378}',
    })
  })

  it('is only there for driving between known places', () => {
    expect(getUberLink({ ...ride, mode: 'transit' })).toBeNull()
    expect(getUberLink({ ...ride, to: { name: 'Somewhere' } })).toBeNull()
  })
})
