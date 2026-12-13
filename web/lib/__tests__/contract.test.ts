import { describe, it, expect } from 'vitest'
import { readFileSync } from 'fs'
import { resolve } from 'path'
import { z } from 'zod'
import { Constraint, PlanWithAlternatives } from '../schema'

// The backend tests its copy of the contract against the same files
function readFixture(name: string) {
  return JSON.parse(readFileSync(resolve(__dirname, '../../../contracts/fixtures', name), 'utf-8'))
}

const PlanRequest = z.object({ constraints: Constraint })

describe('contract fixtures', () => {
  // zod drops fields it doesn't know, so equality also shows that none are missing from the schema
  it.each(['plan-request.json', 'plan-request-nulls.json'])('reads all of %s', name => {
    const fixture = readFixture(name)
    expect(PlanRequest.parse(fixture)).toEqual(fixture)
  })

  it.each(['plan-response.json', 'plan-response-minimal.json'])('reads all of %s', name => {
    const fixture = readFixture(name)
    expect(PlanWithAlternatives.parse(fixture)).toEqual(fixture)
  })
})
