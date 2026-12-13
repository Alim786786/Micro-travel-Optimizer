'use client'

import { useEffect } from 'react'
import { divIcon } from 'leaflet'
import { MapContainer, Marker, Polyline, Popup, TileLayer, useMap } from 'react-leaflet'
import { Plan } from '../lib/schema'
import { getMapLines, getMapMarkers, LatLon } from '../lib/planMap'

// Leaflet needs a browser, so load this component with ssr: false
export default function PlanMap({ plan }: { plan: Plan }) {
  const markers = getMapMarkers(plan)
  const lines = getMapLines(plan)

  return (
    <MapContainer center={markers[0].position} zoom={13} style={{ height: '100%', width: '100%' }}>
      <TileLayer
        attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
        url="https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png"
      />
      <FitToPlan plan={plan} />
      {lines.map((line, index) => (
        <Polyline
          key={index}
          positions={line.points}
          pathOptions={{ color: line.color, weight: line.dashed ? 4 : 6, opacity: 0.85, dashArray: line.dashed ? '4 8' : undefined }}
        />
      ))}
      {markers.map(marker => (
        <Marker key={marker.label} position={marker.position} icon={createIcon(marker.label)}>
          <Popup>
            {marker.names.map(name => (
              <div key={name} className="font-semibold">{name}</div>
            ))}
          </Popup>
        </Marker>
      ))}
    </MapContainer>
  )
}

/** Shows the whole plan, also when a new one replaces it. */
function FitToPlan({ plan }: { plan: Plan }) {
  const map = useMap()
  useEffect(() => {
    const points: LatLon[] = [
      ...getMapMarkers(plan).map(marker => marker.position),
      ...getMapLines(plan).flatMap(line => line.points),
    ]
    if (points.length > 0) {
      map.fitBounds(points, { padding: [30, 30], maxZoom: 16 })
    }
  }, [map, plan])
  return null
}

function createIcon(label: string) {
  return divIcon({
    className: '', // no default white box
    html: `<div class="plan-marker">${label}</div>`,
    iconSize: [28, 28],
    iconAnchor: [14, 14],
    popupAnchor: [0, -14],
  })
}
