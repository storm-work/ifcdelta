import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from './client'
import type { DiffStatus, ItemFilter, VersionStatus } from './types'

export const keys = {
  projects: ['projects'] as const,
  project: (id: string) => ['project', id] as const,
  versions: (projectId: string) => ['versions', projectId] as const,
  diffs: (projectId: string) => ['diffs', projectId] as const,
  diff: (id: string) => ['diff', id] as const,
  items: (id: string, filter: ItemFilter) => ['items', id, filter] as const,
  item: (id: string, globalId: string) => ['item', id, globalId] as const,
}

const busyVersion = (s: VersionStatus) => s === 'Uploaded' || s === 'Parsing'
const busyDiff = (s: DiffStatus) => s === 'Queued' || s === 'Running'

// SignalR (useProjectProgress) refreshes these instantly; the slow polling below is only a fallback.

export function useInfo() {
  return useQuery({ queryKey: ['info'], queryFn: api.getInfo, staleTime: Infinity })
}

export function useProjects() {
  return useQuery({ queryKey: keys.projects, queryFn: api.listProjects })
}

export function useProject(id: string) {
  return useQuery({ queryKey: keys.project(id), queryFn: () => api.getProject(id) })
}

export function useCreateProject() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: api.createProject,
    onSuccess: () => client.invalidateQueries({ queryKey: keys.projects }),
  })
}

export function useVersions(projectId: string | undefined) {
  return useQuery({
    queryKey: keys.versions(projectId ?? ''),
    queryFn: () => api.listVersions(projectId!),
    enabled: !!projectId,
    refetchInterval: (q) => (q.state.data?.some((v) => busyVersion(v.status)) ? 3000 : false),
  })
}

export function useDiffs(projectId: string) {
  return useQuery({
    queryKey: keys.diffs(projectId),
    queryFn: () => api.listDiffs(projectId),
    refetchInterval: (q) => (q.state.data?.some((d) => busyDiff(d.status)) ? 3000 : false),
  })
}

export function useCreateDiff(projectId: string) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ from, to }: { from: string; to: string }) => api.createDiff(projectId, from, to),
    onSuccess: () => client.invalidateQueries({ queryKey: keys.diffs(projectId) }),
  })
}

export function useDiff(id: string) {
  return useQuery({
    queryKey: keys.diff(id),
    queryFn: () => api.getDiff(id),
    refetchInterval: (q) => (q.state.data && busyDiff(q.state.data.run.status) ? 2000 : false),
  })
}

export function useDiffItems(id: string, filter: ItemFilter, enabled: boolean) {
  return useQuery({
    queryKey: keys.items(id, filter),
    queryFn: () => api.getItems(id, filter),
    enabled,
    placeholderData: keepPreviousData, // keep the table steady while paging/filtering
  })
}

export function useDiffItem(id: string, globalId: string | null) {
  return useQuery({
    queryKey: keys.item(id, globalId ?? ''),
    queryFn: () => api.getItem(id, globalId!),
    enabled: !!globalId,
  })
}
