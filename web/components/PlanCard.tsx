'use client'

import { Leg, Plan, PlanWithAlternatives, Step } from '../lib/schema'
import { formatCost, formatDate, formatDuration, formatTiming, getUberLink } from '../lib/planFormat'
import { appendTelemetry } from '../lib/personalization/store'
import { getPrimaryMode, getTotalDistanceMeters } from '../lib/personalization/utils'

interface PlanCardProps {
  plan: PlanWithAlternatives
  usesRideService: boolean // driving is by Uber, Lyft or taxi instead of your own car
  explanation: string
}

const MODES: Record<Leg['mode'], { icon: string; name: string; color: string }> = {
  transit: { icon: '🚌', name: 'TTC', color: 'bg-blue-100 text-blue-800' },
  drive: { icon: '🚗', name: 'Drive', color: 'bg-green-100 text-green-800' },
  walk: { icon: '🚶', name: 'Walk', color: 'bg-orange-100 text-orange-800' },
}

export default function PlanCard({ plan, usesRideService, explanation }: PlanCardProps) {
  const { legs, total_minutes, total_cost, date, feasibility_notes } = plan.plan
  const { faster, cheaper } = plan.alternatives

  const handleUsePlan = () => {
    appendTelemetry({
      ts: Date.now(),
      event: 'plan_chosen',
      chosen_mode: getPrimaryMode(plan.plan),
      distance_m: getTotalDistanceMeters(plan.plan),
      context: {
        total_minutes,
        leg_count: legs.length,
        has_alternatives: !!(faster || cheaper),
      },
    })
  }

  return (
    <div className="space-y-6">
      {/* Main Plan */}
      <div className="bg-white/80 backdrop-blur-sm rounded-2xl shadow-xl border border-gray-200/50 p-8">
        <div className="flex justify-between items-start mb-6">
          <div className="flex items-center">
            <div className="w-10 h-10 bg-gradient-to-r from-blue-500 to-purple-500 rounded-xl flex items-center justify-center mr-3">
              <svg className="w-5 h-5 text-white" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M9 5H7a2 2 0 00-2 2v10a2 2 0 002 2h8a2 2 0 002-2V7a2 2 0 00-2-2h-2M9 5a2 2 0 002 2h2a2 2 0 002-2M9 5a2 2 0 012-2h2a2 2 0 012 2m-3 7h3m-3 4h3m-6-4h.01M9 16h.01" />
              </svg>
            </div>
            <div>
              <h2 className="text-2xl font-bold text-gray-800">Your Optimized Plan</h2>
              {date && <div className="text-sm text-gray-500">{formatDate(date)}</div>}
            </div>
          </div>
          {legs.length > 0 && (
            <div className="text-right">
              <div className="text-3xl font-bold bg-gradient-to-r from-blue-600 to-purple-600 bg-clip-text text-transparent">
                {formatDuration(total_minutes)}
              </div>
              <div className="text-sm font-medium text-gray-500">
                Travel Time{total_cost !== undefined && ` • ${formatCost(total_cost)}`}
              </div>
            </div>
          )}
        </div>

        {feasibility_notes && feasibility_notes.length > 0 && (
          <div className="mb-6 p-4 bg-amber-50 border-2 border-amber-200 text-amber-800 rounded-xl">
            <div className="flex items-center mb-2">
              <svg className="w-5 h-5 mr-2" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M12 8v4m0 4h.01M21 12a9 9 0 11-18 0 9 9 0 0118 0z" />
              </svg>
              <div className="font-semibold">Important Notes:</div>
            </div>
            <ul className="list-disc list-inside text-sm space-y-1">
              {feasibility_notes.map((note, index) => (
                <li key={index}>{note}</li>
              ))}
            </ul>
          </div>
        )}

        {legs.length === 0 ? (
          <p className="text-gray-600">There are no trips in this plan.</p>
        ) : (
          <>
            <div className="space-y-4">
              {legs.map((leg, index) => (
                <LegCard key={index} leg={leg} uberLink={usesRideService ? getUberLink(leg) : null} />
              ))}
            </div>

            <div className="mt-6 pt-6 border-t border-gray-200/50">
              <button
                onClick={handleUsePlan}
                className="w-full bg-gradient-to-r from-green-600 to-emerald-600 text-white py-4 px-8 rounded-xl font-semibold text-lg hover:from-green-700 hover:to-emerald-700 transform hover:scale-[1.02] transition-all duration-200 shadow-lg hover:shadow-xl"
              >
                <div className="flex items-center justify-center">
                  <svg className="w-5 h-5 mr-2" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                    <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M5 13l4 4L19 7" />
                  </svg>
                  Use This Plan
                </div>
              </button>
            </div>
          </>
        )}
      </div>

      {/* Alternatives */}
      {(faster || cheaper) && (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
          {faster && <AlternativeCard title="⚡ Faster Alternative" color="text-green-600" plan={faster} />}
          {cheaper && <AlternativeCard title="💰 Cheaper Alternative" color="text-blue-600" plan={cheaper} />}
        </div>
      )}

      {/* Explanation */}
      {explanation && legs.length > 0 && (
        <div className="bg-white/80 backdrop-blur-sm rounded-2xl shadow-xl border border-gray-200/50 p-8">
          <div className="flex items-center mb-6">
            <div className="w-10 h-10 bg-gradient-to-r from-purple-500 to-pink-500 rounded-xl flex items-center justify-center mr-3">
              <svg className="w-5 h-5 text-white" fill="none" stroke="currentColor" viewBox="0 0 24 24">
                <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M9 12h6m-6 4h6m2 5H7a2 2 0 01-2-2V5a2 2 0 012-2h5.586a1 1 0 01.707.293l5.414 5.414a1 1 0 01.293.707V19a2 2 0 01-2 2z" />
              </svg>
            </div>
            <h3 className="text-2xl font-bold text-gray-800">Plan Summary</h3>
          </div>
          <div className="prose prose-lg max-w-none">
            <div className="bg-gradient-to-r from-blue-50 to-purple-50 rounded-xl p-6 border-2 border-gray-200/50">
              <div className="text-gray-800 leading-relaxed font-medium whitespace-pre-wrap text-base">
                {explanation}
              </div>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}

function LegCard({ leg, uberLink }: { leg: Leg; uberLink: string | null }) {
  const mode = MODES[leg.mode]
  return (
    <div className="p-4 bg-white/60 backdrop-blur-sm border-2 border-gray-200/50 rounded-xl hover:border-blue-300/50 transition-all duration-200">
      <div className="flex items-start space-x-4">
        <div className="flex-shrink-0 w-12 h-12 bg-gradient-to-r from-blue-500 to-purple-500 rounded-xl flex items-center justify-center">
          <span className="text-2xl">{mode.icon}</span>
        </div>
        <div className="flex-1 min-w-0">
          <div className="font-semibold text-gray-800 mb-1">
            {leg.from.name} <span className="text-gray-400">→</span> {leg.to.name}
          </div>
          <div className="flex flex-wrap items-center gap-2 text-sm text-gray-600 mb-1">
            <span className="font-medium">{leg.depart_time} - {leg.arrive_time}</span>
            <span className="px-2 py-1 bg-blue-100 text-blue-700 rounded-full text-xs font-medium">
              {formatDuration(leg.minutes)}
            </span>
            {leg.cost !== undefined && leg.mode !== 'walk' && (
              <span className="px-2 py-1 bg-gray-100 text-gray-700 rounded-full text-xs font-medium">
                {formatCost(leg.cost)}
              </span>
            )}
            {leg.estimated && (
              <span className="px-2 py-1 bg-amber-100 text-amber-800 rounded-full text-xs font-medium">Estimated</span>
            )}
          </div>
          {leg.notes && <div className="text-xs text-gray-500 italic">{leg.notes}</div>}
        </div>
        <span className={`flex-shrink-0 px-3 py-1 rounded-full text-xs font-semibold ${mode.color}`}>{mode.name}</span>
      </div>

      {leg.steps && leg.steps.length > 0 && (
        <ol className="mt-3 ml-16 space-y-2 border-l-2 border-gray-200 pl-4">
          {leg.steps.map((step, index) => (
            <StepRow key={index} step={step} />
          ))}
        </ol>
      )}

      {uberLink && (
        <div className="mt-3 ml-16">
          <a
            href={uberLink}
            target="_blank"
            rel="noopener noreferrer"
            className="inline-block bg-black text-white text-sm font-semibold px-4 py-2 rounded-lg hover:bg-gray-800 transition-colors"
          >
            Open in Uber
          </a>
          <div className="text-xs text-gray-500 mt-1">
            Fills in this pickup and drop-off. Uber shows its own price, for a ride now.
          </div>
        </div>
      )}
    </div>
  )
}

function StepRow({ step }: { step: Step }) {
  const timing = formatTiming(step)
  return (
    <li className="text-sm text-gray-700">
      <span className="text-gray-500 tabular-nums mr-2">{step.depart_time}</span>
      {step.mode === 'walk' ? (
        <>🚶 Walk to {step.to.name}</>
      ) : (
        <>
          <span
            className="inline-block px-2 rounded font-bold text-xs leading-5 mr-1"
            style={{ backgroundColor: step.route?.color ?? '#2563eb', color: step.route?.text_color ?? '#ffffff' }}
          >
            {step.route?.short_name ?? step.route?.long_name ?? 'TTC'}
          </span>
          {step.headsign && <span className="font-medium">{step.headsign}</span>}
          {timing && (
            <span
              className={`inline-block ml-2 px-2 rounded-full text-xs leading-5 font-medium ${timing.isLive ? 'bg-green-100 text-green-800' : 'bg-gray-100 text-gray-700'}`}
            >
              {timing.isLive && <strong>Live · </strong>}
              {timing.text}
            </span>
          )}
          <div className="text-xs text-gray-500">
            {step.from.name} → {step.to.name}, arrives {step.arrive_time}
          </div>
          {step.alerts?.map((alert, index) => (
            <div
              key={index}
              className={`mt-1 px-2 py-1 rounded text-xs ${alert.effect === 'no_service' ? 'bg-red-50 text-red-800' : 'bg-amber-50 text-amber-800'}`}
            >
              <strong>{alert.effect === 'no_service' ? 'May not run' : 'TTC alert'}</strong> · {alert.text}
              {alert.url && (
                <>
                  {' '}
                  <a href={alert.url} target="_blank" rel="noopener noreferrer" className="underline whitespace-nowrap">
                    Details
                  </a>
                </>
              )}
            </div>
          ))}
        </>
      )}
    </li>
  )
}

function AlternativeCard({ title, color, plan }: { title: string; color: string; plan: Plan }) {
  return (
    <div className="bg-white/80 backdrop-blur-sm rounded-2xl shadow-xl border border-gray-200/50 p-6">
      <h3 className={`text-lg font-bold mb-2 ${color}`}>{title}</h3>
      <div className={`text-lg font-bold mb-4 ${color}`}>
        {formatDuration(plan.total_minutes)} travel
        {plan.total_cost !== undefined && ` • ${formatCost(plan.total_cost)}`}
      </div>
      <div className="space-y-3">
        {plan.legs.map((leg, index) => (
          <div key={index} className="flex items-center space-x-3 text-sm">
            <span className="text-lg">{MODES[leg.mode].icon}</span>
            <div className="flex-1">
              <div className="font-medium text-gray-800">{leg.from.name} → {leg.to.name}</div>
              <div className="text-xs text-gray-500">
                {leg.depart_time} - {leg.arrive_time} • {formatDuration(leg.minutes)}
              </div>
            </div>
          </div>
        ))}
      </div>
      {plan.feasibility_notes && plan.feasibility_notes.length > 0 && (
        <ul className="mt-4 text-xs text-amber-800 list-disc list-inside space-y-1">
          {plan.feasibility_notes.map((note, index) => (
            <li key={index}>{note}</li>
          ))}
        </ul>
      )}
    </div>
  )
}
