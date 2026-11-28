import { reactive } from 'vue'

const KEY = 'certsprint.password'
export const session = reactive({ password: localStorage.getItem(KEY) || '', toast: null })

export function login(pw) { localStorage.setItem(KEY, pw); session.password = pw }
export function logout() { localStorage.removeItem(KEY); session.password = '' }

let toastTimer
export function toast(msg, type = 'success') {
  session.toast = { msg, type }
  clearTimeout(toastTimer)
  toastTimer = setTimeout(() => (session.toast = null), 3000)
}

export async function api(path, { method = 'GET', body, form, blob } = {}) {
  const headers = { 'X-App-Password': session.password }
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  const res = await fetch('/api' + path, {
    method, headers, body: form ?? (body !== undefined ? JSON.stringify(body) : undefined),
  })
  if (res.status === 401) { logout(); throw new Error('Password salah') }
  if (!res.ok) {
    const err = await res.json().catch(() => ({}))
    const msg = err.error || err.title || `HTTP ${res.status}`
    toast(msg, 'error')
    throw new Error(msg)
  }
  if (blob) return res.blob()
  return res.status === 204 ? null : res.json()
}

export const fmt = (n, d = 1) => (n ?? 0).toLocaleString('id-ID', { maximumFractionDigits: d })
export const statusBadge = (s) => ({
  Belum: 'badge-ghost', InProgress: 'badge-warning', Done: 'badge-success', Skipped: 'badge-neutral', Retired: 'badge-error', Buffer: 'badge-info',
}[s] || 'badge-ghost')
