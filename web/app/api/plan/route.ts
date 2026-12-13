import { NextRequest, NextResponse } from 'next/server'
import { Constraint } from '../../../lib/schema'
import { planRoute } from '../../../lib/optimize/plan'

export async function POST(request: NextRequest) {
  try {
    const { constraints } = await request.json()
    
    if (!constraints) {
      return NextResponse.json(
        { error: 'Constraints are required' },
        { status: 400 }
      )
    }
    
    const validatedConstraints = Constraint.parse(constraints)
    
    return NextResponse.json(await planRoute(validatedConstraints))
  } catch (error) {
    console.error('Planning error:', error)
    
    if (error instanceof Error) {
      return NextResponse.json(
        { error: error.message },
        { status: 400 }
      )
    }
    
    return NextResponse.json(
      { error: 'Failed to generate plan' },
      { status: 500 }
    )
  }
}
