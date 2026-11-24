import type { ApiErrorShape, Dashboard, DemoEmail, ModelStatus, Provider, Session, User, VisitType } from './types'

export class ApiError extends Error {
  status: number

  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const method = init?.method ?? 'GET'
  const response = await fetch(path, {
    ...init,
    credentials: 'include',
    headers: {
      ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
      ...(method !== 'GET' ? { 'X-AccessFlow-Request': 'web' } : {}),
      ...init?.headers,
    },
  })

  if (!response.ok) {
    let payload: ApiErrorShape = {}
    try {
      payload = (await response.json()) as ApiErrorShape
    } catch {
      payload = {}
    }
    const validation = payload.errors ? Object.values(payload.errors).flat()[0] : undefined
    throw new ApiError(response.status, validation ?? payload.detail ?? payload.message ?? payload.title ?? 'Something went wrong.')
  }

  if (response.status === 204) return undefined as T
  return (await response.json()) as T
}

export const api = {
  me: () => request<User>('/api/auth/me'),
  login: (email: string, password: string, rememberMe: boolean) =>
    request<User>('/api/auth/login', { method: 'POST', body: JSON.stringify({ email, password, rememberMe }) }),
  register: (fullName: string, email: string, password: string) =>
    request<User>('/api/auth/register', { method: 'POST', body: JSON.stringify({ fullName, email, password }) }),
  logout: () => request<{ message: string }>('/api/auth/logout', { method: 'POST' }),
  forgotPassword: (email: string) =>
    request<{ message: string }>('/api/auth/forgot-password', { method: 'POST', body: JSON.stringify({ email }) }),
  resetPassword: (email: string, token: string, newPassword: string) =>
    request<{ message: string }>('/api/auth/reset-password', { method: 'POST', body: JSON.stringify({ email, token, newPassword }) }),
  sessions: () => request<Session[]>('/api/auth/sessions'),
  revokeSession: (id: string) =>
    request<{ message: string }>(`/api/auth/sessions/${id}`, { method: 'DELETE' }),
  revokeOtherSessions: () =>
    request<{ message: string }>('/api/auth/sessions', { method: 'DELETE' }),
  demoInbox: () => request<DemoEmail[]>('/api/demo/inbox'),
  dashboard: () => request<Dashboard>('/api/dashboard'),
  modelStatus: () => request<ModelStatus>('/api/model/status'),
  providers: () => request<Provider[]>('/api/providers'),
  visitTypes: () => request<VisitType[]>('/api/visit-types'),
  createAppointment: (payload: { providerId: string; visitTypeId: string; startsAtUtc: string; patientName: string; patientEmail: string; patientPhone?: string }) =>
    request('/api/appointments', { method: 'POST', body: JSON.stringify(payload) }),
  confirmAppointment: (id: string) =>
    request<{ message: string }>(`/api/appointments/${id}/confirm`, { method: 'POST' }),
  rescheduleAppointment: (id: string, startsAtUtc: string) =>
    request<{ message: string }>(`/api/appointments/${id}/reschedule`, { method: 'POST', body: JSON.stringify({ startsAtUtc }) }),
  checkInAppointment: (id: string) =>
    request<{ message: string }>(`/api/appointments/${id}/check-in`, { method: 'POST' }),
  completeAppointment: (id: string) =>
    request<{ message: string }>(`/api/appointments/${id}/complete`, { method: 'POST' }),
  markNoShow: (id: string) =>
    request<{ message: string }>(`/api/appointments/${id}/no-show`, { method: 'POST' }),
  cancelAppointment: (id: string, reason: string) =>
    request<{ message: string }>(`/api/appointments/${id}/cancel`, { method: 'POST', body: JSON.stringify({ reason }) }),
  createWaitlist: (payload: { patientName: string; patientEmail: string; patientPhone?: string; visitTypeId: string; preferredProviderId?: string; earliestAtUtc: string; latestAtUtc: string }) =>
    request('/api/waitlist', { method: 'POST', body: JSON.stringify(payload) }),
  acceptOffer: (token: string) =>
    request<{ message: string }>(`/api/offers/${token}/accept`, { method: 'POST' }),
  declineOffer: (token: string) =>
    request<{ message: string }>(`/api/offers/${token}/decline`, { method: 'POST' }),
}
