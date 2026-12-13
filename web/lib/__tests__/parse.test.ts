import { describe, it, expect } from 'vitest'
import { parseArriveWindow, parseConstraints, parseEndTime } from '../replicate'

const README_EXAMPLE =
  'I leave from 285 Yonge St at 2:40 pm, pick up my sister at Jarvis Collegiate around 3:15 (not later than 3:25), then No Frills for 20 minutes, prefer subway, and be home near Donlands by 6.'

describe('parseEndTime', () => {
  it('reads a bare hour as the next occurrence after the start time', () => {
    expect(parseEndTime('home by 6', '14:40')).toBe('18:00')
    expect(parseEndTime('home by 6:30', '14:40')).toBe('18:30')
  })

  it('keeps a bare hour that is already after the start time', () => {
    expect(parseEndTime('done by 11', '09:00')).toBe('11:00')
    expect(parseEndTime('done by 6', null)).toBe('06:00')
  })

  it('respects explicit am/pm', () => {
    expect(parseEndTime('home by 6pm', null)).toBe('18:00')
    expect(parseEndTime('home by 6 PM', null)).toBe('18:00')
    expect(parseEndTime('home by 6:45 p.m.', null)).toBe('18:45')
    expect(parseEndTime('back by 11am', '09:00')).toBe('11:00')
    expect(parseEndTime('back by 12pm', '09:00')).toBe('12:00')
    expect(parseEndTime('out by 12am', '20:00')).toBe('00:00')
  })

  it('accepts 24-hour times as-is', () => {
    expect(parseEndTime('home by 18:00', '14:40')).toBe('18:00')
  })

  it('uses the last "by" deadline in the text', () => {
    expect(parseEndTime('drop off by 3:25, home by 6', '14:40')).toBe('18:00')
  })

  it('returns null when there is no deadline', () => {
    expect(parseEndTime('pick up groceries', '14:40')).toBeNull()
    expect(parseEndTime('stand by me', '14:40')).toBeNull()
  })
})

describe('parseArriveWindow', () => {
  it('infers pm for bare times after an afternoon start', () => {
    expect(parseArriveWindow(' around 3:15 (not later than 3:25)', '14:40')).toEqual(['15:15', '15:25'])
  })

  it('gives a single time a 15-minute window', () => {
    expect(parseArriveWindow(' at 4pm', '14:40')).toEqual(['16:00', '16:15'])
    expect(parseArriveWindow(' around 3:50', '14:40')).toEqual(['15:50', '16:05'])
  })

  it('ignores durations and clauses without a time', () => {
    expect(parseArriveWindow(' for 20 minutes', '14:40')).toBeNull()
    expect(parseArriveWindow('', '14:40')).toBeNull()
  })
})

describe('parseConstraints', () => {
  it('parses the README example with an 18:00 deadline', async () => {
    const constraints = await parseConstraints(README_EXAMPLE)

    expect(constraints.start_after).toBe('14:40')
    expect(constraints.must_end_by).toBe('18:00')
    expect(constraints.stops[0].arrive_window).toEqual(['15:15', '15:25'])
    expect(constraints.stops[1].arrive_window).toBeUndefined()
    expect(constraints.stops.map((s: any) => s.name)).toEqual([
      'Jarvis Collegiate',
      'No Frills',
      'Home near Donlands',
    ])
    expect(constraints.stops[2].is_final).toBe(true)
  })

  it('keeps stops whose names mention Donlands', async () => {
    const constraints = await parseConstraints(
      'I leave from 285 Yonge St at 2:40 pm, then Donlands Station for 10 minutes, and be home near Danforth by 6.'
    )

    expect(constraints.stops.map((s: any) => s.name)).toContain('Donlands Station')
  })
})
