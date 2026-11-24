import type { ApiErrorShape, Dashboard, ModelStatus, User } from './types'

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
  dashboard: () => request<Dashboard>('/api/dashboard'),
  modelStatus: () => request<ModelStatus>('/api/model/status'),
  confirmAppointment: (id: string) =>
    request<{ message: string }>(`/api/appointments/${id}/confirm`, { method: 'POST' }),
  cancelAppointment: (id: string, reason: string) =>
    request<{ message: string }>(`/api/appointments/${id}/cancel`, { method: 'POST', body: JSON.stringify({ reason }) }),
  acceptOffer: (token: string) =>
    request<{ message: string }>(`/api/offers/${token}/accept`, { method: 'POST' }),
  declineOffer: (token: string) =>
    request<{ message: string }>(`/api/offers/${token}/decline`, { method: 'POST' }),
}
