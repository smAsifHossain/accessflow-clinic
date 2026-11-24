export interface User {
  id: string
  fullName: string
  email: string
  roles: string[]
}

export interface RiskFactor {
  label: string
  impact: string
  detail: string
}

export interface Appointment {
  id: string
  patientName: string
  patientEmail: string
  providerName: string
  providerInitials: string
  providerColor: string
  visitType: string
  locationName: string
  startsAtUtc: string
  endsAtUtc: string
  status: string
  riskProbability: number
  riskLevel: 'Low' | 'Medium' | 'High'
  modelVersion: string
  riskFactors: RiskFactor[]
}

export interface WaitlistEntry {
  id: string
  patientName: string
  visitType: string
  preferredProvider?: string
  earliestAtUtc: string
  latestAtUtc: string
  status: string
  createdAtUtc: string
}

export interface Offer {
  id: string
  patientName: string
  providerName: string
  visitType: string
  startsAtUtc: string
  expiresAtUtc: string
  status: string
  publicToken: string
}

export interface Dashboard {
  clinicName: string
  generatedAtUtc: string
  metrics: {
    appointmentsToday: number
    highRiskToday: number
    activeWaitlist: number
    recoveredSlotsThisMonth: number
    expectedAttendanceRate: number
    pendingOffers: number
  }
  appointments: Appointment[]
  waitlist: WaitlistEntry[]
  offers: Offer[]
}

export interface ModelStatus {
  available: boolean
  modelVersion: string
  servingMode: string
  detail: string
}

export interface Provider {
  id: string
  name: string
  specialty: string
  initials: string
  accentColor: string
}

export interface VisitType {
  id: string
  name: string
  durationMinutes: number
}

export interface Session {
  id: string
  device: string
  ipAddress: string
  createdAtUtc: string
  lastSeenAtUtc: string
  isCurrent: boolean
}

export interface DemoEmail {
  id: string
  recipient: string
  subject: string
  body: string
  actionToken?: string
  createdAtUtc: string
}

export interface ApiErrorShape {
  title?: string
  detail?: string
  message?: string
  errors?: Record<string, string[]>
}
