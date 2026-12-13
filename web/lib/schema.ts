import { z } from 'zod'

// Base types
export const StopRef = z.object({
  name: z.string(),
  lat: z.number().nullable().optional(),
  lon: z.number().nullable().optional(),
  address: z.string().nullable().optional(),
})

export const Stop = StopRef.extend({
  by: z.enum(['transit', 'drive', 'walk']).nullable().optional(),
  arrive_window: z.tuple([z.string(), z.string()]).nullable().optional(),
  service_min: z.number().nullable().optional(),
  priority: z.number().min(1).max(3).nullable().optional(),
  is_final: z.boolean().nullable().optional(), // must be the last stop visited (e.g. home)
})

export const Preferences = z.object({
  modePriority: z.array(z.enum(['transit', 'drive', 'walk'])).optional(),
  minimizeTransfers: z.boolean().nullable().optional(),
  minimizeCost: z.boolean().nullable().optional(),
  avoidHighways: z.boolean().nullable().optional(),
  driveWith: z.enum(['own_car', 'ride_service']).nullable().optional(), // own_car when missing
})

export const Constraint = z.object({
  origin: StopRef.nullable().optional(),
  date: z.string().nullable().optional(), // "YYYY-MM-DD", today in Toronto when missing
  start_after: z.string().nullable().optional(), // "HH:MM"
  must_end_by: z.string().nullable().optional(), // "HH:MM"
  stops: z.array(Stop),
  preferences: Preferences.optional(),
})

// One walk or ride of a transit leg
export const Step = z.object({
  mode: z.enum(['transit', 'walk']),
  from: StopRef,
  to: StopRef,
  depart_time: z.string(),
  arrive_time: z.string(),
  route: z.object({
    id: z.string(),
    short_name: z.string().optional(),
    long_name: z.string().optional(),
    type: z.number(), // GTFS: 0 = streetcar, 1 = subway, 3 = bus
    color: z.string().optional(), // "#RRGGBB"
    text_color: z.string().optional(),
  }).optional(),
  headsign: z.string().optional(),
  timing: z.enum(['live', 'scheduled']).optional(), // rides only; live = the TTC's current prediction of depart_time, and no closure
  delay_min: z.number().optional(), // late compared to the timetable (negative = early), included in the times
  alerts: z.array(z.object({ // rides only, the worst first; "no_service" means that the ride may not run
    effect: z.enum(['no_service', 'reduced_service', 'significant_delays', 'detour', 'modified_service', 'stop_moved', 'other']),
    text: z.string(), // in the TTC's own words
    url: z.string().optional(),
  })).optional(),
  geometry: z.array(z.tuple([z.number(), z.number()])).optional(), // [lon, lat], rides of the main plan only
})

export const Leg = z.object({
  from: StopRef,
  to: StopRef,
  mode: z.enum(['transit', 'drive', 'walk']),
  depart_time: z.string(),
  arrive_time: z.string(),
  minutes: z.number(),
  notes: z.string().optional(),
  cost: z.number().optional(), // Canadian dollars
  transfers: z.number().optional(), // transit only
  estimated: z.boolean().optional(), // guessed from the distance
  steps: z.array(Step).optional(), // transit only
})

export const Plan = z.object({
  legs: z.array(Leg),
  total_minutes: z.number(),
  feasibility_notes: z.array(z.string()).optional(),
  date: z.string().optional(), // "YYYY-MM-DD"
  total_cost: z.number().optional(),
})

export const PlanWithAlternatives = z.object({
  plan: Plan,
  alternatives: z.object({
    faster: Plan.optional(),
    cheaper: Plan.optional(),
  }),
  feasibility_notes: z.array(z.string()).optional(),
})

// Type exports
export type StopRef = z.infer<typeof StopRef>
export type Stop = z.infer<typeof Stop>
export type Preferences = z.infer<typeof Preferences>
export type Constraint = z.infer<typeof Constraint>
export type Step = z.infer<typeof Step>
export type Leg = z.infer<typeof Leg>
export type Plan = z.infer<typeof Plan>
export type PlanWithAlternatives = z.infer<typeof PlanWithAlternatives>

// Utility functions
export function parseTime(timeStr: string): number {
  const [hours, minutes] = timeStr.split(':').map(Number)
  return hours * 60 + minutes
}

export function formatTime(minutes: number): string {
  const hours = Math.floor(minutes / 60)
  const mins = minutes % 60
  return `${hours.toString().padStart(2, '0')}:${mins.toString().padStart(2, '0')}`
}
