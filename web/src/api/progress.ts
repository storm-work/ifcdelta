import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { apiBase } from './client'
import { keys } from './hooks'
import type { ProgressEvent } from './types'

export type LiveState = 'connecting' | 'live' | 'offline'

/**
 * Subscribes to the API's SignalR hub for one project. Returns the latest progress event per
 * version/diff id, and refreshes the cached queries as soon as a status changes.
 */
export function useProjectProgress(projectId: string | undefined) {
  const client = useQueryClient()
  const [events, setEvents] = useState<Record<string, ProgressEvent>>({})
  const [state, setState] = useState<LiveState>('connecting')

  useEffect(() => {
    if (!projectId) return
    let disposed = false
    const connection = new HubConnectionBuilder()
      .withUrl(`${apiBase}/hubs/progress`)
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build()

    connection.on('progress', (e: ProgressEvent) => {
      setEvents((prev) => ({ ...prev, [e.id]: e }))
      if (e.kind === 'version') {
        void client.invalidateQueries({ queryKey: keys.versions(e.projectId) })
      } else {
        void client.invalidateQueries({ queryKey: keys.diffs(e.projectId) })
        void client.invalidateQueries({ queryKey: keys.diff(e.id) })
      }
    })

    const watch = () => connection.invoke('Watch', projectId)
    connection.onreconnecting(() => setState('connecting'))
    connection.onreconnected(() => {
      setState('live')
      void watch()
    })
    connection.onclose(() => !disposed && setState('offline'))

    connection
      .start()
      .then(watch)
      .then(() => !disposed && setState('live'))
      .catch(() => !disposed && setState('offline'))

    return () => {
      disposed = true
      if (connection.state !== HubConnectionState.Disconnected) void connection.stop()
    }
  }, [projectId, client])

  return { events, state }
}
