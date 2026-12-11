import { api, download } from '@/shared/api/client'
import type { AdminUser, RoleTemplate } from './adminApi'

export type Effect = 'Allow' | 'Deny'
export interface Override { permission: string; effect: Effect }
export interface PermissionGroup { module: string; items: { code: string; description: string; requires: string[] }[] }
export interface Restriction {
  warehouseIds: string[]; zoneIds: string[]; categoryIds: string[]
  maxRefundAmount: number | null; maxDiscountPercent: number | null; accessExpiresAt: string | null
  allowedHourFromUtc: number | null; allowedHourToUtc: number | null; allowedIps: string[]
}
export interface Preview {
  userId: string; name: string; canSignIn: boolean; signInBlockedReason: string | null
  sections: { key: string; title: string }[]
  permissions: { code: string; module: string; description: string; granted: boolean; source: string; templates: string[] }[]
  warnings: string[]
}
export type FullAdmin = AdminUser & { restriction?: Restriction | null }
export interface TemplateUser { id: string; name: string; email: string | null; isBlocked: boolean }
export interface Setting { key: string; title: string; type: 'number' | 'text'; value: string; isDefault: boolean; updatedAt: string | null }
export type ApprovalStatus = 'Pending' | 'Approved' | 'Rejected'
export interface Approval {
  id: string; requestedByName: string | null; action: string; payloadJson: string; status: ApprovalStatus
  decisionComment: string | null; createdAt: string; decidedAt: string | null
}

const put = (body: unknown) => ({ method: 'PUT', body })

export const superApi = {
  catalog: () => api<PermissionGroup[]>('/superadmin/permissions/catalog'),
  saveTemplate: (id: string | null, b: { name: string; description: string | null; permissions: string[] }) =>
    api<RoleTemplate>(id ? `/superadmin/role-templates/${id}` : '/superadmin/role-templates', { method: id ? 'PUT' : 'POST', body: b }),
  deleteTemplate: (id: string) => api(`/superadmin/role-templates/${id}`, { method: 'DELETE' }),
  templateUsage: (id: string) => api<TemplateUser[]>(`/superadmin/role-templates/${id}/usage`),

  setRestrictions: (id: string, b: Restriction) => api<FullAdmin>(`/superadmin/admins/${id}/restrictions`, put(b)),
  preview: (id: string) => api<Preview>(`/superadmin/admins/${id}/preview`),
  copyPermissions: (id: string, sourceId: string, copyRestrictions: boolean) =>
    api<FullAdmin>(`/superadmin/admins/${id}/copy-permissions`, { method: 'POST', body: { sourceId, copyRestrictions } }),
  deleteAdmin: (id: string) => api(`/superadmin/admins/${id}`, { method: 'DELETE' }),

  settings: () => api<Setting[]>('/superadmin/settings'),
  saveSettings: (values: Record<string, string>) => api<Setting[]>('/superadmin/settings', put({ values })),

  approvals: (status: ApprovalStatus | '') => api<Approval[]>(`/superadmin/approval-requests${status ? `?status=${status}` : ''}`),
  decide: (id: string, approve: boolean, comment: string | null) =>
    api(`/superadmin/approval-requests/${id}/decision`, { method: 'POST', body: { approve, comment } }),

  exportAudit: (action: string) => download(`/superadmin/audit-log/export${action ? `?action=${encodeURIComponent(action)}` : ''}`, 'audit.csv'),
}
