import { NextRequest, NextResponse } from 'next/server'

// The API started by docker compose. Compose and the Aspire AppHost set BACKEND_URL themselves
const DEFAULT_BACKEND_URL = 'http://127.0.0.1:8080'

// Finding an address can take a second for each stop
const TIMEOUT_MS = 60_000

// Hands the request to the .NET planner, so that the browser only ever talks to this site
export async function POST(request: NextRequest) {
  const backend = process.env.BACKEND_URL || DEFAULT_BACKEND_URL
  let response: Response
  let body: any
  try {
    response = await fetch(new URL('/api/plan', backend), {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: await request.text(),
      cache: 'no-store',
      signal: AbortSignal.timeout(TIMEOUT_MS),
    })
    body = await response.json().catch(error => {
      if (error instanceof SyntaxError) return null // not JSON
      throw error
    })
  } catch (error) {
    if (error instanceof Error && error.name === 'TimeoutError') {
      return fail(504, 'The trip planner took too long to answer. Please try again.')
    }

    console.error(`The planner at ${backend} could not be reached:`, error)
    return fail(502, "Can't reach the trip planner. Check that the backend is running (the README explains how).")
  }

  if (response.ok && body?.plan) {
    return NextResponse.json(body)
  }

  if (response.status < 500 && typeof body?.error === 'string') {
    return fail(response.status, body.error)
  }

  console.error(`The planner at ${backend} answered with status ${response.status}`)
  return fail(502, 'Something went wrong in the trip planner. Please try again.')
}

function fail(status: number, error: string) {
  return NextResponse.json({ error }, { status })
}
