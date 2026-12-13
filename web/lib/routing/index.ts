import type { RoutingProvider, GeocodeResult, TravelTimeResult } from '../../types/planner.d.ts'
import { OpenRouteServiceProvider } from './ors'

export type { RoutingProvider, GeocodeResult, TravelTimeResult }

export function createRoutingProvider(): RoutingProvider {
  const provider = process.env.ROUTING_PROVIDER || 'ors'
  
  if (provider === 'ors') {
    return new OpenRouteServiceProvider()
  } else {
    throw new Error(`Unsupported routing provider: ${provider}`)
  }
}
