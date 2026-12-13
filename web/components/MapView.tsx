'use client'

import dynamic from 'next/dynamic'
import { Plan } from '../lib/schema'
import { getMapMarkers } from '../lib/planMap'

const PlanMap = dynamic(() => import('./PlanMap'), {
  ssr: false,
  loading: () => <div className="w-full h-full flex items-center justify-center text-gray-600">Loading map...</div>,
})

export default function MapView({ plan }: { plan: Plan }) {
  if (getMapMarkers(plan).length === 0) {
    return null
  }

  return (
    <div className="bg-white/80 backdrop-blur-sm rounded-2xl shadow-xl border border-gray-200/50 p-8">
      <div className="flex items-center mb-6">
        <div className="w-10 h-10 bg-gradient-to-r from-purple-500 to-pink-500 rounded-xl flex items-center justify-center mr-3">
          <svg className="w-5 h-5 text-white" fill="none" stroke="currentColor" viewBox="0 0 24 24">
            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M9 20l-5.447-2.724A1 1 0 013 16.382V5.618a1 1 0 011.447-.894L9 7m0 13l6-3m-6 3V7m6 10l4.553 2.276A1 1 0 0021 18.382V7.618a1 1 0 00-.553-.894L15 4m0 13V4m0 0L9 7" />
          </svg>
        </div>
        <h3 className="text-2xl font-bold text-gray-800">Route Map</h3>
      </div>

      {/* isolate keeps Leaflet's own layers below the sticky header */}
      <div className="w-full h-80 rounded-xl overflow-hidden relative isolate border-2 border-gray-200/50">
        <PlanMap plan={plan} />
      </div>

      <p className="mt-4 text-xs text-gray-500">
        S is the start, and the numbers are the stops in order. Solid lines are TTC rides. Dashed lines are straight
        lines between two places, not the path to walk or drive.
      </p>
    </div>
  )
}
