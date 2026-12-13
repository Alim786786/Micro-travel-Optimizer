import { afterEach, beforeEach, describe, it, expect, vi } from 'vitest'
import { NextRequest } from 'next/server'
import { POST } from '../../app/api/plan/route'

const REQUEST = { constraints: { stops: [{ name: 'Union Station' }] } }
const RESULT = { plan: { legs: [], total_minutes: 0 }, alternatives: {} }

const backend = vi.fn()

function send() {
  return POST(new NextRequest('http://localhost:3000/api/plan', { method: 'POST', body: JSON.stringify(REQUEST) }))
}

beforeEach(() => {
  backend.mockReset()
  vi.stubGlobal('fetch', backend)
  vi.stubEnv('BACKEND_URL', 'http://api:8080')
  vi.spyOn(console, 'error').mockImplementation(() => {})
})

afterEach(() => {
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
  vi.restoreAllMocks()
})

describe('POST /api/plan', () => {
  it('passes the request to the backend and returns its plan', async () => {
    backend.mockResolvedValue(Response.json(RESULT))

    const response = await send()

    expect(response.status).toBe(200)
    expect(await response.json()).toEqual(RESULT)
    const [url, init] = backend.mock.calls[0]
    expect(String(url)).toBe('http://api:8080/api/plan')
    expect(JSON.parse(init.body)).toEqual(REQUEST)
  })

  it("shows the backend's message when the request is wrong", async () => {
    backend.mockResolvedValue(Response.json({ error: 'Every stop needs a name.' }, { status: 400 }))

    const response = await send()

    expect(response.status).toBe(400)
    expect(await response.json()).toEqual({ error: 'Every stop needs a name.' })
  })

  it('says so when the backend is not running', async () => {
    backend.mockRejectedValue(new TypeError('fetch failed'))

    const response = await send()

    expect(response.status).toBe(502)
    expect((await response.json()).error).toMatch(/Can't reach the trip planner/)
  })

  it('says so when the backend takes too long', async () => {
    backend.mockRejectedValue(new DOMException('The operation timed out', 'TimeoutError'))

    const response = await send()

    expect(response.status).toBe(504)
    expect((await response.json()).error).toMatch(/took too long/)
  })

  it.each([
    ['a crash', () => Response.json({ error: 'secret detail' }, { status: 500 })],
    ['an answer that is not JSON', () => new Response('<html>', { status: 200 })],
    ['an answer without a plan', () => Response.json({})],
  ])('hides the details of %s', async (_, answer) => {
    backend.mockResolvedValue(answer())

    const response = await send()

    expect(response.status).toBe(502)
    expect(await response.json()).toEqual({ error: 'Something went wrong in the trip planner. Please try again.' })
  })
})
