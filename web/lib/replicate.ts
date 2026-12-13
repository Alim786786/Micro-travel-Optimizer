import Replicate from 'replicate'
import { formatTime, parseTime } from './schema'

const replicate = new Replicate({
  auth: process.env.REPLICATE_API_TOKEN,
})

// Matches "6", "6:30", "6pm", "6:30 p.m."; groups are hours, minutes, a|p
const TIME = String.raw`(\d{1,2})(?::(\d{2}))?(?!\d)\s*(?:([ap])\.?m\b\.?)?`

/**
 * Convert a matched time to "HH:MM". When no am/pm is given, the hour is
 * assumed to be the next occurrence after `after` ("leave at 2:40 pm ... by 6"
 * means 18:00).
 */
function toClockTime(match: RegExpMatchArray, after: string | null): string | null {
  let hours = parseInt(match[1])
  const minutes = match[2] ? parseInt(match[2]) : 0
  const period = match[3]?.toLowerCase()
  if (hours > 23 || minutes > 59) return null

  if (period) {
    if (hours > 12) return null
    if (period === 'p' && hours !== 12) hours += 12
    if (period === 'a' && hours === 12) hours = 0
  } else if (hours < 12 && after && hours * 60 + minutes <= parseTime(after)) {
    hours += 12
  }

  return formatTime(hours * 60 + minutes)
}

/** Extract the final "by <time>" deadline, e.g. "by 6", "by 6pm", "by 6:30 p.m.". */
export function parseEndTime(text: string, startAfter: string | null): string | null {
  const matches = [...text.matchAll(new RegExp(String.raw`\bby\s+${TIME}`, 'gi'))]
  const match = matches[matches.length - 1]
  return match ? toClockTime(match, startAfter) : null
}

/**
 * Extract an arrival window from the clause describing a stop, e.g.
 * "around 3:15 (not later than 3:25)" -> ["15:15", "15:25"] after a 2:40 pm start.
 * A single time gets a 15-minute window.
 */
export function parseArriveWindow(clause: string, startAfter: string | null): [string, string] | null {
  const startMatch = clause.match(new RegExp(String.raw`\b(?:at|around)\s+${TIME}`, 'i'))
  const start = startMatch ? toClockTime(startMatch, startAfter) : null
  if (!start) return null

  const endMatch = clause.match(new RegExp(String.raw`\b(?:not\s+later\s+than|by|before)\s+${TIME}`, 'i'))
  const end = endMatch ? toClockTime(endMatch, start) : null
  return [start, end ?? formatTime(parseTime(start) + 15)]
}

export async function parseConstraints(text: string): Promise<any> {
  // Fallback parser for when Replicate is not available
  console.log('Using fallback parser for:', text)
  
  // Simple regex-based parsing for common patterns
  const constraints: any = {
    origin: null,
    start_after: null,
    must_end_by: null,
    stops: [],
    preferences: {
      modePriority: ['transit', 'drive', 'walk']
    }
  }

  // Extract time patterns
  const timePatterns = [
    /(\d{1,2}):(\d{2})\s*(am|pm)/gi,
    /at\s+(\d{1,2}):(\d{2})/gi,
    /around\s+(\d{1,2}):(\d{2})/gi
  ]

  // Extract location patterns
  const locationPatterns = [
    /from\s+([^,]+?)(?:\s+at|\s+around|$)/gi,
    /at\s+([^,]+?)(?:\s+at|\s+around|$)/gi,
    /pick\s+up.*?at\s+([^,]+?)(?:\s+at|\s+around|$)/gi
  ]

  // Extract start time
  const startMatch = text.match(/(\d{1,2}):(\d{2})\s*(am|pm)/i)
  if (startMatch) {
    let hours = parseInt(startMatch[1])
    const minutes = parseInt(startMatch[2])
    const period = startMatch[3].toLowerCase()
    
    if (period === 'pm' && hours !== 12) hours += 12
    if (period === 'am' && hours === 12) hours = 0
    
    constraints.start_after = `${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}`
  }

  constraints.must_end_by = parseEndTime(text, constraints.start_after)

  // Extract origin
  const originMatch = text.match(/from\s+([^,]+?)(?:\s+at|\s+around|$)/i)
  if (originMatch) {
    constraints.origin = {
      name: originMatch[1].trim(),
      address: originMatch[1].trim()
    }
  }

  // Extract stops with their times
  const stopMatches = [
    ...text.matchAll(/pick\s+up.*?at\s+([^,]+?)(?:\s+at|\s+around|\s+(\d{1,2}):(\d{2})\s*(am|pm)|$)/gi),
    ...text.matchAll(/then\s+([^,]+?)(?:\s+for|\s+at|\s+around|\s+(\d{1,2}):(\d{2})\s*(am|pm)|$)/gi)
  ]

  stopMatches.forEach((match, index) => {
    const stopName = match[1].trim()
    if (stopName && !/\bhome\b/i.test(stopName)) {
      const stop: any = {
        name: stopName,
        service_min: 20, // Default service time
        priority: 2 as 2
      }

      // The clause describing this stop runs from its name to the next comma
      const clause = text.slice(match.index! + match[0].indexOf(stopName) + stopName.length).split(',')[0]
      const arriveWindow = parseArriveWindow(clause, constraints.start_after)
      if (arriveWindow) {
        stop.arrive_window = arriveWindow
      }

      constraints.stops.push(stop)
    }
  })

  // Add home as final destination
  const homeMatch = text.match(/home\s+near\s+([^,]+?)(?:\s+by|$)/i)
  if (homeMatch) {
    constraints.stops.push({
      name: `Home near ${homeMatch[1]}`,
      service_min: 0,
      priority: 1 as 1,
      is_final: true
    })
  }

  // Set mode preference
  if (text.toLowerCase().includes('subway') || text.toLowerCase().includes('transit')) {
    constraints.preferences.modePriority = ['transit', 'drive', 'walk']
  }

  console.log('Parsed constraints:', JSON.stringify(constraints, null, 2))
  return constraints
}

export async function explainPlan(plan: any, constraints: any): Promise<string> {
  const prompt = `Summarize the commuter's plan: (1) 1-paragraph overview with total time & #stops; (2) bulleted step-by-step with ETAs and label 'tight' if <5 min slack; (3) one Faster and one Cheaper alternative with 1–2 concrete changes; (4) gentle warning if must_end_by may be missed. Output plain text.

Plan: ${JSON.stringify(plan, null, 2)}
Constraints: ${JSON.stringify(constraints, null, 2)}`

  try {
    const output = await replicate.run(
      "mistralai/mistral-7b-instruct-v0.1",
      {
        input: {
          prompt,
          max_tokens: 1500,
          temperature: 0.3,
        }
      }
    ) as string[]

    return output.join('')
  } catch (error) {
    console.error('Replicate explanation error:', error)
    return 'Unable to generate explanation at this time.'
  }
}
