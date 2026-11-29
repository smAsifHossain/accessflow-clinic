import { FormEvent, ReactNode, useCallback, useEffect, useState } from 'react'
import { api, ApiError } from './api'
import type { Appointment, Dashboard, DemoEmail, ModelStatus, Offer, Provider, Session, User, VisitType, WaitlistEntry } from './types'

type AuthMode = 'login' | 'register' | 'forgot' | 'reset'
type View = 'overview' | 'schedule' | 'waitlist' | 'model' | 'account'
type Toast = { message: string; tone: 'success' | 'error' }
type IconName = 'grid' | 'calendar' | 'users' | 'spark' | 'logout' | 'refresh' | 'clock' | 'arrow' | 'shield' | 'mail' | 'check' | 'close'

const iconPaths: Record<IconName, ReactNode> = {
  grid: <><rect x="3" y="3" width="7" height="7" rx="2"/><rect x="14" y="3" width="7" height="7" rx="2"/><rect x="3" y="14" width="7" height="7" rx="2"/><rect x="14" y="14" width="7" height="7" rx="2"/></>,
  calendar: <><rect x="3" y="5" width="18" height="16" rx="3"/><path d="M16 3v4M8 3v4M3 10h18"/></>,
  users: <><path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75"/></>,
  spark: <><path d="m12 3-1.5 4.5L6 9l4.5 1.5L12 15l1.5-4.5L18 9l-4.5-1.5L12 3Z"/><path d="m5 15-.8 2.2L2 18l2.2.8L5 21l.8-2.2L8 18l-2.2-.8L5 15ZM19 14l-.8 2.2L16 17l2.2.8L19 20l.8-2.2L22 17l-2.2-.8L19 14Z"/></>,
  logout: <><path d="M10 17l5-5-5-5M15 12H3"/><path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4"/></>,
  refresh: <><path d="M20 11a8 8 0 1 0-2.34 5.66"/><path d="M20 4v7h-7"/></>,
  clock: <><circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/></>,
  arrow: <><path d="M5 12h14M13 6l6 6-6 6"/></>,
  shield: <><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10Z"/><path d="m9 12 2 2 4-4"/></>,
  mail: <><rect x="3" y="5" width="18" height="14" rx="2"/><path d="m3 7 9 6 9-6"/></>,
  check: <path d="m5 12 4 4L19 6"/>,
  close: <path d="m6 6 12 12M18 6 6 18"/>,
}

function Icon({ name, size = 18 }: { name: IconName; size?: number }) {
  return <svg className="icon" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{iconPaths[name]}</svg>
}

const dateTime = new Intl.DateTimeFormat(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' })
const shortDate = new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric' })
const timeOnly = new Intl.DateTimeFormat(undefined, { hour: 'numeric', minute: '2-digit' })

export default function App() {
  const [booting, setBooting] = useState(true)
  const [user, setUser] = useState<User | null>(null)
  const [dashboard, setDashboard] = useState<Dashboard | null>(null)
  const [modelStatus, setModelStatus] = useState<ModelStatus | null>(null)
  const [view, setView] = useState<View>('overview')
  const [selected, setSelected] = useState<Appointment | null>(null)
  const [createModal, setCreateModal] = useState<'appointment' | 'waitlist' | null>(null)
  const [rescheduleTarget, setRescheduleTarget] = useState<Appointment | null>(null)
  const [cancelTarget, setCancelTarget] = useState<Appointment | null>(null)
  const [resetIntent, setResetIntent] = useState<{ email: string; token: string } | null>(null)
  const [toast, setToast] = useState<Toast | null>(null)

  const loadDashboard = useCallback(async (currentUser: User) => {
    const isStaff = currentUser.roles.some((role) => ['Administrator', 'Scheduler', 'Clinician'].includes(role))
    if (!isStaff) {
      setDashboard(null)
      return
    }
    const [dashboardData, modelData] = await Promise.all([
      api.dashboard(),
      api.modelStatus().catch(() => ({ available: false, modelVersion: 'baseline-logistic-v1', servingMode: 'In-process fallback', detail: 'Model health is unavailable.' })),
    ])
    setDashboard(dashboardData)
    setModelStatus(modelData)
  }, [])

  useEffect(() => {
    void (async () => {
      try {
        const current = await api.me()
        setUser(current)
        await loadDashboard(current)
      } catch {
        setUser(null)
      } finally {
        setBooting(false)
      }
    })()
  }, [loadDashboard])

  useEffect(() => {
    if (!toast) return
    const timer = window.setTimeout(() => setToast(null), 4200)
    return () => window.clearTimeout(timer)
  }, [toast])

  const logout = async () => {
    await api.logout()
    setView('overview')
    setUser(null)
    setDashboard(null)
    setModelStatus(null)
  }

  if (booting) return <LoadingScreen />
  if (!user) return <AuthScreen initialReset={resetIntent} onResetComplete={() => setResetIntent(null)} onAuthenticated={async (authenticated) => { setResetIntent(null); setView('overview'); setUser(authenticated); await loadDashboard(authenticated) }} />
  if (!dashboard) return <PatientHome user={user} onLogout={logout} />
  const canManageClinic = user.roles.some((role) => role === 'Administrator' || role === 'Scheduler')

  const refresh = async () => {
    const updated = await api.dashboard()
    setDashboard(updated)
    if (selected) setSelected(updated.appointments.find((item) => item.id === selected.id) ?? null)
  }

  const mutate = async (action: () => Promise<{ message: string }>) => {
    try {
      const result = await action()
      setToast({ message: result.message, tone: 'success' })
      setSelected(null)
      await refresh()
    } catch (error) {
      setToast({ message: error instanceof Error ? error.message : 'The action could not be completed.', tone: 'error' })
    }
  }

  const created = async (message: string) => {
    setCreateModal(null)
    setRescheduleTarget(null)
    setToast({ message, tone: 'success' })
    await refresh()
  }

  const refreshWithFeedback = async () => {
    try {
      await refresh()
      setToast({ message: 'Workspace data refreshed.', tone: 'success' })
    } catch (error) {
      setToast({ message: error instanceof Error ? error.message : 'Workspace data could not be refreshed.', tone: 'error' })
    }
  }

  const cancelled = async (message: string) => {
    setCancelTarget(null)
    setSelected(null)
    setToast({ message, tone: 'success' })
    await refresh()
  }

  const beginPasswordReset = async (email: string, token: string) => {
    await api.logout()
    setResetIntent({ email, token })
    setUser(null)
    setDashboard(null)
    setModelStatus(null)
  }

  return (
    <div className="app-shell">
      <Sidebar view={view} setView={setView} user={user} waitlistCount={dashboard.metrics.activeWaitlist} onLogout={logout} />
      <main className="main-content">
        <Header clinicName={dashboard.clinicName} user={user} onRefresh={refreshWithFeedback} onAccount={() => setView('account')} />
        <div className="content-frame">
          {view === 'overview' && <Overview dashboard={dashboard} modelStatus={modelStatus} canManageClinic={canManageClinic} onViewSchedule={() => setView('schedule')} onSelect={setSelected} onConfirm={(item) => void mutate(() => api.confirmAppointment(item.id))} onCancel={setCancelTarget} onAccept={(offer) => void mutate(() => api.acceptOffer(offer.publicToken))} />}
          {view === 'schedule' && <Schedule appointments={dashboard.appointments} canManageClinic={canManageClinic} onCreate={() => setCreateModal('appointment')} onSelect={setSelected} onConfirm={(item) => void mutate(() => api.confirmAppointment(item.id))} onCancel={setCancelTarget} />}
          {view === 'waitlist' && <WaitlistPanel entries={dashboard.waitlist} offers={dashboard.offers} canManageClinic={canManageClinic} onCreate={() => setCreateModal('waitlist')} onAccept={(offer) => void mutate(() => api.acceptOffer(offer.publicToken))} onDecline={(offer) => void mutate(() => api.declineOffer(offer.publicToken))} />}
          {view === 'model' && <ModelPanel dashboard={dashboard} modelStatus={modelStatus} />}
          {view === 'account' && <AccountPanel user={user} onLogout={logout} onUseReset={(email, token) => void beginPasswordReset(email, token)} />}
        </div>
      </main>
      {selected && <RiskDrawer appointment={selected} canManageClinic={canManageClinic} onClose={() => setSelected(null)} onConfirm={() => void mutate(() => api.confirmAppointment(selected.id))} onReschedule={() => { setRescheduleTarget(selected); setSelected(null) }} onCancel={() => { setCancelTarget(selected); setSelected(null) }} onCheckIn={() => void mutate(() => api.checkInAppointment(selected.id))} onComplete={() => void mutate(() => api.completeAppointment(selected.id))} onNoShow={() => void mutate(() => api.markNoShow(selected.id))} />}
      {createModal === 'appointment' && <AppointmentModal onClose={() => setCreateModal(null)} onCreated={(message) => void created(message)} />}
      {createModal === 'waitlist' && <WaitlistModal onClose={() => setCreateModal(null)} onCreated={(message) => void created(message)} />}
      {rescheduleTarget && <RescheduleModal appointment={rescheduleTarget} onClose={() => setRescheduleTarget(null)} onCreated={(message) => void created(message)} />}
      {cancelTarget && <CancelAppointmentModal appointment={cancelTarget} onClose={() => setCancelTarget(null)} onCancelled={(message) => void cancelled(message)} />}
      {toast && <div className={`toast ${toast.tone}`} role={toast.tone === 'error' ? 'alert' : 'status'}><span><Icon name={toast.tone === 'error' ? 'close' : 'check'} size={16} /></span>{toast.message}</div>}
    </div>
  )
}

function LoadingScreen() {
  return <div className="loading-screen"><BrandMark /><div className="loading-line"><span /></div><p>Preparing clinic operations…</p></div>
}

function BrandMark({ compact = false }: { compact?: boolean }) {
  return <div className={`brand ${compact ? 'brand-compact' : ''}`}><span className="brand-mark"><i /><i /><i /></span><span>AccessFlow</span></div>
}

function AuthScreen({ initialReset, onResetComplete, onAuthenticated }: { initialReset: { email: string; token: string } | null; onResetComplete: () => void; onAuthenticated: (user: User) => Promise<void> }) {
  const [mode, setMode] = useState<AuthMode>(initialReset ? 'reset' : 'login')
  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState(initialReset?.email ?? 'admin@accessflow.local')
  const [password, setPassword] = useState(initialReset ? '' : 'AccessFlow!2026')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [remember, setRemember] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [success, setSuccess] = useState<string | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    setSuccess(null)
    try {
      if (mode === 'forgot') {
        const result = await api.forgotPassword(email)
        setSuccess(`${result.message} In local mode, clinic staff can inspect the demo inbox.`)
      } else if (mode === 'reset') {
        if (!initialReset) throw new ApiError(400, 'The reset action is no longer available.')
        if (password !== confirmPassword) throw new ApiError(400, 'The new passwords do not match.')
        const result = await api.resetPassword(email, initialReset.token, password)
        setMode('login')
        setPassword('')
        setConfirmPassword('')
        setSuccess(result.message)
        onResetComplete()
      } else {
        const authenticated = mode === 'login'
          ? await api.login(email, password, remember)
          : await api.register(fullName, email, password)
        await onAuthenticated(authenticated)
      }
    } catch (cause) {
      setError(cause instanceof ApiError ? cause.message : 'Unable to reach AccessFlow.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="auth-layout">
      <section className="auth-story">
        <BrandMark />
        <div className="auth-copy">
          <span className="eyebrow light">Intelligence for everyday access</span>
          <h1>Fewer empty chairs.<br />More patients seen.</h1>
          <p>AccessFlow helps outpatient teams identify attendance risk early and recover cancelled capacity with a smarter waitlist.</p>
          <div className="promise-list">
            <div><Icon name="spark" /><span><strong>Explainable predictions</strong> that staff can act on</span></div>
            <div><Icon name="clock" /><span><strong>Faster slot recovery</strong> when plans change</span></div>
            <div><Icon name="shield" /><span><strong>Privacy-conscious workflows</strong> built for clinics</span></div>
          </div>
        </div>
        <div className="auth-foot">Local portfolio environment · Synthetic patient data only</div>
      </section>
      <section className="auth-panel">
        <form className="auth-card" onSubmit={submit}>
          <div className="mobile-brand"><BrandMark compact /></div>
          {(mode === 'login' || mode === 'register') && <div className="auth-tabs"><button type="button" className={mode === 'login' ? 'active' : ''} onClick={() => setMode('login')}>Sign in</button><button type="button" className={mode === 'register' ? 'active' : ''} onClick={() => setMode('register')}>Create account</button></div>}
          <div className="auth-heading">
            <span className="eyebrow">{mode === 'reset' ? 'Secure reset' : mode === 'forgot' ? 'Account recovery' : mode === 'register' ? 'Patient access' : 'Welcome back'}</span>
            <h2>{mode === 'reset' ? 'Choose a new password' : mode === 'forgot' ? 'Reset your password' : mode === 'register' ? 'Create your account' : 'Continue to your workspace'}</h2>
            <p>{mode === 'reset' ? 'Use at least 10 characters with upper and lowercase letters, a number, and a symbol.' : mode === 'forgot' ? 'We’ll create a secure reset message if the account exists.' : mode === 'register' ? 'Register for the patient portal in less than a minute.' : 'Use the local demo account or your registered credentials.'}</p>
          </div>
          {mode === 'register' && <Field label="Full name"><input value={fullName} onChange={(event) => setFullName(event.target.value)} autoComplete="name" placeholder="Alex Morgan" required /></Field>}
          <Field label="Email address"><input type="email" value={email} onChange={(event) => setEmail(event.target.value)} autoComplete="email" placeholder="you@clinic.org" readOnly={mode === 'reset'} required /></Field>
          {(mode === 'login' || mode === 'register') && <Field label="Password"><input type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete={mode === 'login' ? 'current-password' : 'new-password'} required /></Field>}
          {mode === 'reset' && <><Field label="New password"><input type="password" value={password} onChange={(event) => setPassword(event.target.value)} autoComplete="new-password" minLength={10} required /></Field><Field label="Confirm new password"><input type="password" value={confirmPassword} onChange={(event) => setConfirmPassword(event.target.value)} autoComplete="new-password" minLength={10} required /></Field></>}
          {mode === 'login' && <div className="form-options"><label className="check-label"><input type="checkbox" checked={remember} onChange={(event) => setRemember(event.target.checked)} /><span>Keep me signed in</span></label><button type="button" className="link-button" onClick={() => setMode('forgot')}>Forgot password?</button></div>}
          {error && <div className="form-message error">{error}</div>}
          {success && <div className="form-message success">{success}</div>}
          <button className="primary-button full" disabled={busy}>{busy ? 'Please wait…' : mode === 'reset' ? 'Update password' : mode === 'forgot' ? 'Create reset message' : mode === 'register' ? 'Create account' : 'Sign in'}<Icon name="arrow" /></button>
          {mode === 'login' && <div className="demo-credentials"><span>Local demo</span><button type="button" onClick={() => { setEmail('admin@accessflow.local'); setPassword('AccessFlow!2026') }}>Use administrator credentials</button><code>admin@accessflow.local · AccessFlow!2026</code></div>}
          {(mode === 'forgot' || mode === 'reset') && <button type="button" className="back-button" onClick={() => { setMode('login'); onResetComplete() }}>← Back to sign in</button>}
        </form>
      </section>
    </div>
  )
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="field"><span>{label}</span>{children}</label>
}

function PatientHome({ user, onLogout }: { user: User; onLogout: () => Promise<void> }) {
  return <div className="patient-page"><header><BrandMark compact /><button className="secondary-button" onClick={() => void onLogout()}><Icon name="logout" /> Sign out</button></header><main><span className="status-dot">Account active</span><h1>Welcome, {user.fullName.split(' ')[0]}.</h1><p>Your patient account is ready. Patient self-scheduling and offer links are the next portal milestone; the staff operations workspace is available through the local administrator demo.</p><div className="patient-card"><Icon name="shield" size={24} /><div><strong>Secure account created</strong><span>{user.email}</span></div></div></main></div>
}

function Sidebar({ view, setView, user, waitlistCount, onLogout }: { view: View; setView: (view: View) => void; user: User; waitlistCount: number; onLogout: () => Promise<void> }) {
  const items: { id: View; label: string; icon: IconName }[] = [
    { id: 'overview', label: 'Overview', icon: 'grid' },
    { id: 'schedule', label: 'Schedule', icon: 'calendar' },
    { id: 'waitlist', label: 'Waitlist', icon: 'users' },
    { id: 'model', label: 'Model insights', icon: 'spark' },
    { id: 'account', label: 'Account', icon: 'shield' },
  ]
  return <aside className="sidebar"><BrandMark compact /><nav>{items.map((item) => <button key={item.id} className={view === item.id ? 'active' : ''} onClick={() => setView(item.id)}><Icon name={item.icon} /><span>{item.label}</span>{item.id === 'waitlist' && <i>{waitlistCount}</i>}</button>)}</nav><div className="sidebar-bottom"><div className="workspace-pill"><span className="avatar">{initials(user.fullName)}</span><div><strong>{user.fullName}</strong><small>{user.roles[0]}</small></div></div><button className="logout-button" title="Sign out" onClick={() => void onLogout()}><Icon name="logout" /></button></div></aside>
}

function Header({ clinicName, user, onRefresh, onAccount }: { clinicName: string; user: User; onRefresh: () => Promise<void>; onAccount: () => void }) {
  const [refreshing, setRefreshing] = useState(false)
  const today = new Intl.DateTimeFormat(undefined, { weekday: 'long', month: 'long', day: 'numeric' }).format(new Date())
  const refresh = async () => { setRefreshing(true); try { await onRefresh() } finally { setRefreshing(false) } }
  return <header className="topbar"><div><span className="topbar-clinic">{clinicName}</span><p>{today}</p></div><div className="topbar-actions"><span className="live-status"><i /> Live local data</span><button className={`icon-button ${refreshing ? 'spinning' : ''}`} disabled={refreshing} onClick={() => void refresh()} title="Refresh data" aria-label="Refresh data"><Icon name="refresh" /></button><button className="top-avatar" onClick={onAccount} title="Open account security" aria-label="Open account security">{initials(user.fullName)}</button></div></header>
}

function Overview({ dashboard, modelStatus, canManageClinic, onViewSchedule, onSelect, onConfirm, onCancel, onAccept }: { dashboard: Dashboard; modelStatus: ModelStatus | null; canManageClinic: boolean; onViewSchedule: () => void; onSelect: (item: Appointment) => void; onConfirm: (item: Appointment) => void; onCancel: (item: Appointment) => void; onAccept: (offer: Offer) => void }) {
  const highRisk = dashboard.appointments.filter((item) => item.riskLevel === 'High')
  return <>
    <section className="page-heading"><div><span className="eyebrow">Operations overview</span><h1>Good morning. Here’s today’s access picture.</h1><p>Prioritize outreach, protect capacity, and move patients into earlier openings.</p></div><span className="model-chip"><Icon name="spark" size={15} /> {modelStatus?.available ? `${modelStatus.modelVersion} live` : 'Baseline fallback live'}</span></section>
    <MetricGrid dashboard={dashboard} />
    <section className="insight-banner"><div className="attendance-ring" style={{ '--value': `${dashboard.metrics.expectedAttendanceRate * 3.6}deg` } as React.CSSProperties}><span>{Math.round(dashboard.metrics.expectedAttendanceRate)}<small>%</small></span></div><div><span className="eyebrow light">Expected attendance</span><h2>Intervention can still move today’s curve.</h2><p>{dashboard.metrics.highRiskToday} appointment{dashboard.metrics.highRiskToday === 1 ? '' : 's'} need attention. Confirmation is the strongest actionable signal in this local baseline.</p></div><div className="risk-legend"><span><i className="low" /> Low risk <strong>{dashboard.appointments.filter((x) => x.riskLevel === 'Low').length}</strong></span><span><i className="medium" /> Medium <strong>{dashboard.appointments.filter((x) => x.riskLevel === 'Medium').length}</strong></span><span><i className="high" /> High risk <strong>{highRisk.length}</strong></span></div></section>
    <div className="dashboard-grid">
      <section className="panel schedule-panel"><PanelHeading title="Upcoming appointments" subtitle="Next seven days, ordered by arrival time" action={{ label: 'View schedule', onClick: onViewSchedule }} /><AppointmentTable appointments={dashboard.appointments.slice(0, 6)} canManageClinic={canManageClinic} onSelect={onSelect} onConfirm={onConfirm} onCancel={onCancel} /></section>
      <aside className="panel attention-panel"><PanelHeading title="Needs attention" subtitle="Highest predicted non-attendance risk" />{highRisk.length === 0 ? <EmptyState icon="check" title="Nothing urgent" text="No high-risk appointments right now." /> : highRisk.slice(0, 3).map((item) => <button className="attention-card" key={item.id} onClick={() => onSelect(item)}><div className="risk-score high">{Math.round(item.riskProbability * 100)}<small>%</small></div><div><strong>{item.patientName}</strong><span>{timeOnly.format(new Date(item.startsAtUtc))} · {item.visitType}</span><small>{item.riskFactors[0]?.label ?? 'Risk signal detected'}</small></div><Icon name="arrow" size={16} /></button>)}</aside>
    </div>
    <div className="dashboard-grid lower-grid"><section className="panel"><PanelHeading title="Waitlist momentum" subtitle={`${dashboard.metrics.activeWaitlist} patients ready for an earlier visit`} /><WaitlistList entries={dashboard.waitlist.slice(0, 4)} /></section><section className="panel"><PanelHeading title="Open slot offers" subtitle="Time-sensitive opportunities to recover capacity" />{dashboard.offers.length ? dashboard.offers.map((offer) => <OfferCard key={offer.id} offer={offer} canManageClinic={canManageClinic} onAccept={onAccept} />) : <EmptyState icon="clock" title="No pending offers" text="Cancel an eligible visit to trigger smart matching." />}</section></div>
  </>
}

function MetricGrid({ dashboard }: { dashboard: Dashboard }) {
  const cards = [
    { label: 'Appointments today', value: dashboard.metrics.appointmentsToday, meta: 'Across 3 providers', tone: 'neutral' },
    { label: 'High-risk visits', value: dashboard.metrics.highRiskToday, meta: 'Outreach recommended', tone: 'danger' },
    { label: 'Active waitlist', value: dashboard.metrics.activeWaitlist, meta: 'Ready to match', tone: 'blue' },
    { label: 'Slots recovered', value: dashboard.metrics.recoveredSlotsThisMonth, meta: 'Last 30 days', tone: 'green' },
  ]
  return <section className="metric-grid">{cards.map((card) => <article className={`metric-card ${card.tone}`} key={card.label}><span>{card.label}</span><strong>{card.value}</strong><small>{card.meta}</small><i /></article>)}</section>
}

function PanelHeading({ title, subtitle, action }: { title: string; subtitle: string; action?: { label: string; onClick: () => void } }) {
  return <div className="panel-heading"><div><h2>{title}</h2><p>{subtitle}</p></div>{action && <button className="panel-action" onClick={action.onClick}>{action.label} <Icon name="arrow" size={14} /></button>}</div>
}

function AppointmentTable({ appointments, canManageClinic, onSelect, onConfirm, onCancel }: { appointments: Appointment[]; canManageClinic: boolean; onSelect: (item: Appointment) => void; onConfirm: (item: Appointment) => void; onCancel: (item: Appointment) => void }) {
  return <div className="appointment-table"><div className="table-head"><span>Time</span><span>Patient</span><span>Visit</span><span>Provider</span><span>Risk</span><span>Status</span><span /></div>{appointments.map((item) => { const active = item.status === 'Scheduled' || item.status === 'Confirmed'; return <div className="appointment-row" key={item.id} role="button" tabIndex={0} onClick={() => onSelect(item)} onKeyDown={(event) => { if (event.key === 'Enter') onSelect(item) }}><div className="time-cell"><strong>{timeOnly.format(new Date(item.startsAtUtc))}</strong><small>{shortDate.format(new Date(item.startsAtUtc))}</small></div><div className="patient-cell"><span className="mini-avatar">{initials(item.patientName)}</span><div><strong>{item.patientName}</strong><small>{item.patientEmail}</small></div></div><div><strong>{item.visitType}</strong><small>{item.locationName}</small></div><div className="provider-cell"><span style={{ background: item.providerColor }}>{item.providerInitials}</span><small>{item.providerName.replace('Dr. ', '')}</small></div><div><RiskPill appointment={item} /></div><div><StatusPill status={item.status} /></div><div className="row-actions" onClick={(event) => event.stopPropagation()}>{canManageClinic && active && item.status !== 'Confirmed' && <button title="Confirm appointment" onClick={() => onConfirm(item)}><Icon name="check" /></button>}{canManageClinic && active && <button title="Cancel appointment" onClick={() => onCancel(item)}><Icon name="close" /></button>}</div></div>})}</div>
}

function RiskPill({ appointment }: { appointment: Appointment }) {
  return <span className={`risk-pill ${appointment.riskLevel.toLowerCase()}`}><i />{Math.round(appointment.riskProbability * 100)}% {appointment.riskLevel}</span>
}

function StatusPill({ status }: { status: string }) {
  return <span className={`status-pill ${status.toLowerCase()}`}>{status}</span>
}

function WaitlistList({ entries }: { entries: WaitlistEntry[] }) {
  return <div className="waitlist-list">{entries.map((entry, index) => <div key={entry.id}><span className="queue-number">{String(index + 1).padStart(2, '0')}</span><span className="mini-avatar soft">{initials(entry.patientName)}</span><div><strong>{entry.patientName}</strong><small>{entry.visitType} · {entry.preferredProvider ?? 'Any provider'}</small></div><span className={`wait-status ${entry.status.toLowerCase()}`}>{entry.status}</span></div>)}</div>
}

function OfferCard({ offer, canManageClinic, onAccept, onDecline }: { offer: Offer; canManageClinic: boolean; onAccept: (offer: Offer) => void; onDecline?: (offer: Offer) => void }) {
  return <div className="offer-card"><div className="offer-icon"><Icon name="clock" /></div><div><span>Expires {timeOnly.format(new Date(offer.expiresAtUtc))}</span><strong>{offer.patientName}</strong><p>{dateTime.format(new Date(offer.startsAtUtc))} with {offer.providerName}</p>{canManageClinic ? <div><button className="small-primary" onClick={() => onAccept(offer)}>Accept for patient</button>{onDecline && <button className="small-quiet" onClick={() => onDecline(offer)}>Decline</button>}</div> : <small className="read-only-note">Scheduler action required</small>}</div></div>
}

function Schedule({ appointments, canManageClinic, onCreate, onSelect, onConfirm, onCancel }: { appointments: Appointment[]; canManageClinic: boolean; onCreate: () => void; onSelect: (item: Appointment) => void; onConfirm: (item: Appointment) => void; onCancel: (item: Appointment) => void }) {
  return <><section className="page-heading compact"><div><span className="eyebrow">Clinic schedule</span><h1>Upcoming appointments</h1><p>Review attendance risk and take action before capacity is lost.</p></div><div className="page-actions"><span className="count-chip">{appointments.length} upcoming</span>{canManageClinic && <button className="primary-button" onClick={onCreate}>New appointment <span>+</span></button>}</div></section><section className="panel full-panel"><AppointmentTable appointments={appointments} canManageClinic={canManageClinic} onSelect={onSelect} onConfirm={onConfirm} onCancel={onCancel} /></section></>
}

function WaitlistPanel({ entries, offers, canManageClinic, onCreate, onAccept, onDecline }: { entries: WaitlistEntry[]; offers: Offer[]; canManageClinic: boolean; onCreate: () => void; onAccept: (offer: Offer) => void; onDecline: (offer: Offer) => void }) {
  return <><section className="page-heading compact"><div><span className="eyebrow">Capacity recovery</span><h1>Smart waitlist</h1><p>Eligible patients are matched by visit type, provider preference, date range, and queue age.</p></div><div className="page-actions"><span className="count-chip">{entries.length} active</span>{canManageClinic && <button className="primary-button" onClick={onCreate}>Add patient <span>+</span></button>}</div></section><div className="two-column"><section className="panel"><PanelHeading title="Patient queue" subtitle="Oldest eligible request receives the first offer" /><WaitlistList entries={entries} /></section><section className="panel"><PanelHeading title="Pending offers" subtitle="Offers expire after 30 minutes" />{offers.length ? offers.map((offer) => <OfferCard key={offer.id} offer={offer} canManageClinic={canManageClinic} onAccept={onAccept} onDecline={onDecline} />) : <EmptyState icon="clock" title="No offer in flight" text="When an appointment is cancelled, AccessFlow will match this queue." />}</section></div></>
}

function ModelPanel({ dashboard, modelStatus }: { dashboard: Dashboard; modelStatus: ModelStatus | null }) {
  const distribution = ['Low', 'Medium', 'High'].map((level) => ({ level, count: dashboard.appointments.filter((item) => item.riskLevel === level).length }))
  const modelLive = modelStatus?.available === true
  return <><section className="page-heading compact"><div><span className="eyebrow">Prediction service</span><h1>Model insights</h1><p>Transparent signals, versioned outputs, and human-controlled interventions.</p></div><span className="model-chip"><i /> {modelStatus?.modelVersion ?? 'checking model…'}</span></section><div className="two-column model-columns"><section className="panel model-card"><span className="eyebrow">Current local model</span><h2>{modelLive ? 'ML.NET LightGBM inference is live' : 'Explainable fallback remains active'}</h2><p>{modelLive ? 'A trained LightGBM classifier is loaded by the dedicated .NET inference service. It scores booking lead time, attendance history, confirmation state, and appointment hour while the API preserves human-readable intervention factors.' : 'The API automatically uses its deterministic logistic baseline when the model process is unavailable. This keeps scheduling operational while surfacing the serving state to staff.'}</p><div className="model-facts"><div><span>Model</span><strong>{modelStatus?.modelVersion ?? 'Loading'}</strong></div><div><span>Thresholds</span><strong>28% · 55%</strong></div><div><span>Serving</span><strong>{modelStatus?.servingMode ?? 'Checking…'}</strong></div><div><span>Fallback</span><strong>Automatic · deterministic</strong></div><div><span>Data store</span><strong>PostgreSQL · EF Core</strong></div></div></section><section className="panel distribution-card"><PanelHeading title="Upcoming risk distribution" subtitle="Live scores from the next seven days" />{distribution.map((item) => <div className="distribution-row" key={item.level}><span>{item.level}</span><div><i className={item.level.toLowerCase()} style={{ width: `${Math.max(7, item.count / Math.max(1, dashboard.appointments.length) * 100)}%` }} /></div><strong>{item.count}</strong></div>)}<p className="model-note"><Icon name="shield" size={17} /> Predictions support staff decisions; they never cancel, deny, or overbook automatically.</p></section></div></>
}

function AccountPanel({ user, onLogout, onUseReset }: { user: User; onLogout: () => Promise<void>; onUseReset: (email: string, token: string) => void }) {
  const [sessions, setSessions] = useState<Session[]>([])
  const [messages, setMessages] = useState<DemoEmail[]>([])
  const [busy, setBusy] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = async () => {
    setError(null)
    try {
      const [sessionData, emailData] = await Promise.all([api.sessions(), api.demoInbox()])
      setSessions(sessionData)
      setMessages(emailData)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Account security data could not be loaded.')
    }
  }

  useEffect(() => { void load() }, [])

  const revoke = async (session: Session) => {
    setBusy(session.id)
    setNotice(null)
    try {
      const result = await api.revokeSession(session.id)
      setNotice(result.message)
      await load()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'The session could not be revoked.')
    } finally {
      setBusy(null)
    }
  }

  const revokeOthers = async () => {
    setBusy('others')
    setNotice(null)
    try {
      const result = await api.revokeOtherSessions()
      setNotice(result.message)
      await load()
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'Other sessions could not be revoked.')
    } finally {
      setBusy(null)
    }
  }

  return <><section className="page-heading compact"><div><span className="eyebrow">Account security</span><h1>Sessions & local inbox</h1><p>Review signed-in devices and exercise the complete password-recovery workflow.</p></div><div className="page-actions"><button className="secondary-button" onClick={() => void load()}><Icon name="refresh" /> Refresh</button><button className="secondary-button" onClick={() => void onLogout()}><Icon name="logout" /> Sign out</button></div></section>{error && <div className="form-message error">{error}</div>}{notice && <div className="form-message success">{notice}</div>}<div className="two-column account-columns"><section className="panel account-card"><div className="account-card-heading"><div><span className="eyebrow">Active sessions</span><h2>{user.fullName}</h2><p>{user.email}</p></div><span className="security-mark"><Icon name="shield" /></span></div><div className="session-list">{sessions.map((session) => <div className="session-row" key={session.id}><span className="session-icon"><Icon name="shield" size={16} /></span><div><strong>{session.device}{session.isCurrent && <i>Current</i>}</strong><span>{session.ipAddress} · Last active {dateTime.format(new Date(session.lastSeenAtUtc))}</span><small>Created {dateTime.format(new Date(session.createdAtUtc))}</small></div>{session.isCurrent ? <span className="current-session">This device</span> : <button className="small-quiet" disabled={busy === session.id} onClick={() => void revoke(session)}>{busy === session.id ? 'Revoking…' : 'Revoke'}</button>}</div>)}</div><button className="danger-button" disabled={busy === 'others' || sessions.every((session) => session.isCurrent)} onClick={() => void revokeOthers()}>{busy === 'others' ? 'Revoking…' : 'Revoke all other sessions'}</button></section><section className="panel account-card"><div className="account-card-heading"><div><span className="eyebrow">Local demo inbox</span><h2>Security messages</h2><p>Tokens are exposed here only for the synthetic local environment.</p></div><span className="security-mark"><Icon name="mail" /></span></div><div className="inbox-list">{messages.length === 0 ? <EmptyState icon="mail" title="Inbox is empty" text="Request a password reset to create a local security message." /> : messages.slice(0, 8).map((message) => <article className="email-row" key={message.id}><div><span>{message.recipient}</span><small>{dateTime.format(new Date(message.createdAtUtc))}</small></div><strong>{message.subject}</strong><p>{message.body}</p>{message.actionToken && <button className="small-primary" onClick={() => onUseReset(message.recipient, message.actionToken!)}>Use password-reset action</button>}</article>)}</div></section></div></>
}

function RiskDrawer({ appointment, canManageClinic, onClose, onConfirm, onReschedule, onCancel, onCheckIn, onComplete, onNoShow }: { appointment: Appointment; canManageClinic: boolean; onClose: () => void; onConfirm: () => void; onReschedule: () => void; onCancel: () => void; onCheckIn: () => void; onComplete: () => void; onNoShow: () => void }) {
  const active = appointment.status === 'Scheduled' || appointment.status === 'Confirmed'
  const now = Date.now()
  const canCheckIn = active && now >= new Date(appointment.startsAtUtc).getTime() - 4 * 60 * 60 * 1000 && now <= new Date(appointment.endsAtUtc).getTime() + 2 * 60 * 60 * 1000
  const canMarkNoShow = active && new Date(appointment.startsAtUtc).getTime() <= now
  return <div className="drawer-backdrop" onMouseDown={onClose}><aside className="risk-drawer" onMouseDown={(event) => event.stopPropagation()}><button className="drawer-close" onClick={onClose}><Icon name="close" /></button><span className="eyebrow">Prediction detail</span><div className="drawer-person"><span className="large-avatar">{initials(appointment.patientName)}</span><div><h2>{appointment.patientName}</h2><p>{appointment.visitType} · {dateTime.format(new Date(appointment.startsAtUtc))}</p></div></div><div className={`risk-hero ${appointment.riskLevel.toLowerCase()}`}><div><span>Non-attendance risk</span><strong>{Math.round(appointment.riskProbability * 100)}<small>%</small></strong></div><RiskPill appointment={appointment} /></div><section className="factor-section"><h3>Why this score</h3><p>Signals are directional explanations, not clinical judgments.</p>{appointment.riskFactors.map((factor) => <div className="factor-row" key={factor.label}><span className={factor.impact}><Icon name={factor.impact === 'decreases' ? 'check' : 'arrow'} size={15} /></span><div><strong>{factor.label}</strong><p>{factor.detail}</p></div><small>{factor.impact}</small></div>)}</section><div className="model-version"><Icon name="spark" /><div><span>Model version</span><strong>{appointment.modelVersion}</strong></div></div>{canManageClinic ? <div className="drawer-actions">{active && appointment.status !== 'Confirmed' && <button className="primary-button full" onClick={onConfirm}>Mark patient confirmed <Icon name="check" /></button>}{canCheckIn && <button className="secondary-button full" onClick={onCheckIn}>Check patient in</button>}{active && <button className="secondary-button full" onClick={onReschedule}>Reschedule visit</button>}{appointment.status === 'CheckedIn' && <button className="primary-button full" onClick={onComplete}>Complete visit <Icon name="check" /></button>}{canMarkNoShow && <button className="danger-button full" onClick={onNoShow}>Mark no-show</button>}{active && <button className="danger-button full" onClick={onCancel}>Cancel appointment</button>}</div> : <p className="form-note">Read-only clinical access. Scheduling changes require an administrator or scheduler.</p>}<button className="secondary-button full" onClick={onClose}>Close details</button></aside></div>
}

function AppointmentModal({ onClose, onCreated }: { onClose: () => void; onCreated: (message: string) => void }) {
  const [providers, setProviders] = useState<Provider[]>([])
  const [visitTypes, setVisitTypes] = useState<VisitType[]>([])
  const [providerId, setProviderId] = useState('')
  const [visitTypeId, setVisitTypeId] = useState('')
  const [patientName, setPatientName] = useState('')
  const [patientEmail, setPatientEmail] = useState('')
  const [patientPhone, setPatientPhone] = useState('')
  const [startsAt, setStartsAt] = useState(() => toLocalInputValue(nextBookableTime()))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    void Promise.all([api.providers(), api.visitTypes()])
      .then(([providerData, visitTypeData]) => {
        setProviders(providerData)
        setVisitTypes(visitTypeData)
        setProviderId(providerData[0]?.id ?? '')
        setVisitTypeId(visitTypeData[0]?.id ?? '')
      })
      .catch((cause) => setError(cause instanceof Error ? cause.message : 'Reference data could not be loaded.'))
  }, [])

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await api.createAppointment({ providerId, visitTypeId, startsAtUtc: new Date(startsAt).toISOString(), patientName, patientEmail, patientPhone: patientPhone || undefined })
      onCreated('Appointment scheduled and scored successfully.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'The appointment could not be scheduled.')
    } finally {
      setBusy(false)
    }
  }

  return <ModalFrame title="Schedule an appointment" subtitle="The attendance model will score the visit immediately." onClose={onClose}><form onSubmit={(event) => void submit(event)}><div className="form-grid"><Field label="Patient name"><input value={patientName} onChange={(event) => setPatientName(event.target.value)} autoComplete="name" required maxLength={120} /></Field><Field label="Patient email"><input type="email" value={patientEmail} onChange={(event) => setPatientEmail(event.target.value)} autoComplete="email" required maxLength={180} /></Field><Field label="Phone (optional)"><input type="tel" value={patientPhone} onChange={(event) => setPatientPhone(event.target.value)} autoComplete="tel" maxLength={30} /></Field><Field label="Start time"><input type="datetime-local" value={startsAt} min={toLocalInputValue(new Date())} onChange={(event) => setStartsAt(event.target.value)} required /></Field><Field label="Provider"><select value={providerId} onChange={(event) => setProviderId(event.target.value)} required disabled={!providers.length}><option value="">Select a provider</option>{providers.map((provider) => <option key={provider.id} value={provider.id}>{provider.name} · {provider.specialty}</option>)}</select></Field><Field label="Visit type"><select value={visitTypeId} onChange={(event) => setVisitTypeId(event.target.value)} required disabled={!visitTypes.length}><option value="">Select a visit type</option>{visitTypes.map((visitType) => <option key={visitType.id} value={visitType.id}>{visitType.name} · {visitType.durationMinutes} min</option>)}</select></Field></div>{error && <div className="form-message error">{error}</div>}<FormActions busy={busy} submitLabel="Schedule appointment" onClose={onClose} /></form></ModalFrame>
}

function WaitlistModal({ onClose, onCreated }: { onClose: () => void; onCreated: (message: string) => void }) {
  const [providers, setProviders] = useState<Provider[]>([])
  const [visitTypes, setVisitTypes] = useState<VisitType[]>([])
  const [visitTypeId, setVisitTypeId] = useState('')
  const [preferredProviderId, setPreferredProviderId] = useState('')
  const [patientName, setPatientName] = useState('')
  const [patientEmail, setPatientEmail] = useState('')
  const [patientPhone, setPatientPhone] = useState('')
  const [earliestAt, setEarliestAt] = useState(() => toLocalInputValue(nextBookableTime()))
  const [latestAt, setLatestAt] = useState(() => toLocalInputValue(new Date(Date.now() + 14 * 86_400_000)))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    void Promise.all([api.providers(), api.visitTypes()])
      .then(([providerData, visitTypeData]) => {
        setProviders(providerData)
        setVisitTypes(visitTypeData)
        setVisitTypeId(visitTypeData[0]?.id ?? '')
      })
      .catch((cause) => setError(cause instanceof Error ? cause.message : 'Reference data could not be loaded.'))
  }, [])

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await api.createWaitlist({ patientName, patientEmail, patientPhone: patientPhone || undefined, visitTypeId, preferredProviderId: preferredProviderId || undefined, earliestAtUtc: new Date(earliestAt).toISOString(), latestAtUtc: new Date(latestAt).toISOString() })
      onCreated('Patient added to the smart waitlist.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'The waitlist request could not be created.')
    } finally {
      setBusy(false)
    }
  }

  return <ModalFrame title="Add to smart waitlist" subtitle="Define the patient’s acceptable window and provider preference." onClose={onClose}><form onSubmit={(event) => void submit(event)}><div className="form-grid"><Field label="Patient name"><input value={patientName} onChange={(event) => setPatientName(event.target.value)} autoComplete="name" required maxLength={120} /></Field><Field label="Patient email"><input type="email" value={patientEmail} onChange={(event) => setPatientEmail(event.target.value)} autoComplete="email" required maxLength={180} /></Field><Field label="Phone (optional)"><input type="tel" value={patientPhone} onChange={(event) => setPatientPhone(event.target.value)} autoComplete="tel" maxLength={30} /></Field><Field label="Visit type"><select value={visitTypeId} onChange={(event) => setVisitTypeId(event.target.value)} required disabled={!visitTypes.length}><option value="">Select a visit type</option>{visitTypes.map((visitType) => <option key={visitType.id} value={visitType.id}>{visitType.name} · {visitType.durationMinutes} min</option>)}</select></Field><Field label="Earliest acceptable time"><input type="datetime-local" value={earliestAt} min={toLocalInputValue(new Date())} onChange={(event) => setEarliestAt(event.target.value)} required /></Field><Field label="Latest acceptable time"><input type="datetime-local" value={latestAt} min={earliestAt} onChange={(event) => setLatestAt(event.target.value)} required /></Field><Field label="Preferred provider"><select value={preferredProviderId} onChange={(event) => setPreferredProviderId(event.target.value)}><option value="">Any available provider</option>{providers.map((provider) => <option key={provider.id} value={provider.id}>{provider.name} · {provider.specialty}</option>)}</select></Field></div>{error && <div className="form-message error">{error}</div>}<FormActions busy={busy} submitLabel="Add to waitlist" onClose={onClose} /></form></ModalFrame>
}

function RescheduleModal({ appointment, onClose, onCreated }: { appointment: Appointment; onClose: () => void; onCreated: (message: string) => void }) {
  const [startsAt, setStartsAt] = useState(() => toLocalInputValue(new Date(appointment.startsAtUtc)))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await api.rescheduleAppointment(appointment.id, new Date(startsAt).toISOString())
      onCreated('Appointment rescheduled and risk score refreshed.')
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'The appointment could not be rescheduled.')
    } finally {
      setBusy(false)
    }
  }

  return <ModalFrame title="Reschedule visit" subtitle={`${appointment.patientName} · ${appointment.visitType}`} onClose={onClose}><form onSubmit={(event) => void submit(event)}><Field label="New start time"><input type="datetime-local" value={startsAt} min={toLocalInputValue(new Date())} onChange={(event) => setStartsAt(event.target.value)} required /></Field><p className="form-note">Rescheduling resets patient confirmation and recalculates non-attendance risk.</p>{error && <div className="form-message error">{error}</div>}<FormActions busy={busy} submitLabel="Save new time" onClose={onClose} /></form></ModalFrame>
}

function CancelAppointmentModal({ appointment, onClose, onCancelled }: { appointment: Appointment; onClose: () => void; onCancelled: (message: string) => void }) {
  const [reason, setReason] = useState('Patient requested cancellation')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const submit = async (event: FormEvent) => {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const result = await api.cancelAppointment(appointment.id, reason)
      onCancelled(result.message)
    } catch (cause) {
      setError(cause instanceof Error ? cause.message : 'The appointment could not be cancelled.')
    } finally {
      setBusy(false)
    }
  }

  return <ModalFrame title="Cancel appointment" subtitle={`${appointment.patientName} · ${dateTime.format(new Date(appointment.startsAtUtc))}`} onClose={onClose}><form onSubmit={(event) => void submit(event)}><Field label="Cancellation reason"><textarea value={reason} onChange={(event) => setReason(event.target.value)} required maxLength={300} rows={4} /></Field><p className="form-note">Cancelling this visit may offer the recovered time to the oldest eligible waitlist patient.</p>{error && <div className="form-message error">{error}</div>}<FormActions busy={busy} submitLabel="Cancel appointment" onClose={onClose} tone="danger" /></form></ModalFrame>
}

function ModalFrame({ title, subtitle, onClose, children }: { title: string; subtitle: string; onClose: () => void; children: ReactNode }) {
  return <div className="modal-backdrop" onMouseDown={onClose}><section className="form-modal" role="dialog" aria-modal="true" aria-labelledby="modal-title" onMouseDown={(event) => event.stopPropagation()}><button className="drawer-close" type="button" aria-label="Close dialog" onClick={onClose}><Icon name="close" /></button><div className="modal-heading"><span className="eyebrow">Clinic operations</span><h2 id="modal-title">{title}</h2><p>{subtitle}</p></div>{children}</section></div>
}

function FormActions({ busy, submitLabel, onClose, tone = 'primary' }: { busy: boolean; submitLabel: string; onClose: () => void; tone?: 'primary' | 'danger' }) {
  return <div className="form-actions"><button className="secondary-button" type="button" onClick={onClose} disabled={busy}>Back</button><button className={tone === 'danger' ? 'danger-button' : 'primary-button'} disabled={busy}>{busy ? 'Saving…' : submitLabel}</button></div>
}

function EmptyState({ icon, title, text }: { icon: IconName; title: string; text: string }) {
  return <div className="empty-state"><span><Icon name={icon} /></span><strong>{title}</strong><p>{text}</p></div>
}

function initials(name: string) {
  return name.split(' ').filter(Boolean).slice(0, 2).map((part) => part[0]).join('').toUpperCase()
}

function nextBookableTime() {
  const value = new Date(Date.now() + 24 * 60 * 60 * 1000)
  value.setMinutes(0, 0, 0)
  return value
}

function toLocalInputValue(value: Date) {
  const local = new Date(value.getTime() - value.getTimezoneOffset() * 60_000)
  return local.toISOString().slice(0, 16)
}
