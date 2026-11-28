<script setup>
import { ref, computed, onMounted, onUnmounted } from 'vue'
import { api, toast, fmt, statusBadge } from '../api'

const d = ref(null)
const certId = ref(localStorage.getItem('certsprint.logCert') || '')
const hours = ref('')
const busy = ref(false)

const SW = 'certsprint.stopwatchStart'
const startedAt = ref(Number(localStorage.getItem(SW)) || 0)
const now = ref(Date.now())
let timer
const elapsed = computed(() => (startedAt.value ? now.value - startedAt.value : 0))
const elapsedText = computed(() => {
  const s = Math.floor(elapsed.value / 1000)
  return [Math.floor(s / 3600), Math.floor((s % 3600) / 60), s % 60].map((n) => String(n).padStart(2, '0')).join(':')
})

const MONTH_KEY = 'certsprint.dashboardMonth'
const month = ref(localStorage.getItem(MONTH_KEY) || '') // '' = bulan berjalan
const monthLabel = computed(() => d.value?.months.find((m) => m.index === d.value.selectedMonth)?.label ?? `Bulan ${d.value?.selectedMonth}`)

async function load() {
  d.value = await api('/dashboard' + (month.value ? `?month=${month.value}` : ''))
  if (!d.value.logOptions.some((c) => String(c.id) === String(certId.value))) certId.value = d.value.logOptions[0]?.id ?? ''
}

function toggleStopwatch() {
  if (startedAt.value) {
    hours.value = Math.max(0.01, Math.round((elapsed.value / 3_600_000) * 100) / 100)
    startedAt.value = 0
    localStorage.removeItem(SW)
  } else {
    startedAt.value = Date.now()
    localStorage.setItem(SW, String(startedAt.value))
  }
}

function changeMonth() {
  if (month.value) localStorage.setItem(MONTH_KEY, month.value)
  else localStorage.removeItem(MONTH_KEY)
  load()
}

async function log() {
  const h = Number(String(hours.value).replace(',', '.'))
  if (!certId.value || !(h > 0 && h <= 24)) return toast('Pilih sertifikasi & isi jam (0–24)', 'error')
  busy.value = true
  try {
    await api('/log', { method: 'POST', body: { certificationId: Number(certId.value), hours: h } })
    localStorage.setItem('certsprint.logCert', certId.value)
    toast(`+${fmt(h, 2)} jam tercatat`)
    hours.value = ''
    await load()
  } finally { busy.value = false }
}

async function markDone(s) {
  await api(`/sprints/${s.id}`, { method: 'PUT', body: { ...s, status: s.status === 'Done' ? 'Belum' : 'Done' } })
  await load()
}

async function reschedule(s) {
  const r = await api(`/sprints/${s.id}/reschedule`, { method: 'POST' })
  toast(`Dipindah ke ${r.to.date}`)
  await load()
}

const pct = (a, b) => (b ? Math.min(100, Math.round((a / b) * 100)) : 0)

onMounted(() => { load(); timer = setInterval(() => (now.value = Date.now()), 1000) })
onUnmounted(() => clearInterval(timer))
</script>

<template>
  <div v-if="!d" class="flex justify-center p-10"><span class="loading loading-spinner loading-lg" /></div>
  <div v-else class="grid gap-4">
    <!-- Month filter -->
    <div class="flex flex-wrap items-center gap-2">
      <span class="text-sm opacity-70">Bulan:</span>
      <select v-model="month" class="select select-sm w-full sm:w-auto" @change="changeMonth">
        <option value="">Bulan berjalan (Bulan {{ d.currentMonth }})</option>
        <option v-for="m in d.months" :key="m.index" :value="String(m.index)">{{ m.label }} · {{ m.period }}</option>
      </select>
      <span class="text-sm opacity-70">
        {{ d.monthSummary.done }}/{{ d.monthSummary.items }} item selesai ·
        {{ fmt(d.monthSummary.loggedHours, 2) }}/{{ fmt(d.monthSummary.plannedHours) }} jam
      </span>
      <progress class="progress progress-success w-full" :value="pct(d.monthSummary.loggedHours, d.monthSummary.plannedHours)" max="100" />
    </div>

    <!-- Quick Log Bar -->
    <div class="card bg-base-100 shadow-sm">
      <div class="card-body p-4 gap-3">
        <h2 class="font-semibold">Quick Log</h2>
        <div class="flex flex-col md:flex-row gap-2">
          <select v-model="certId" class="select w-full md:flex-1">
            <option v-if="!d.logOptions.length" value="" disabled>Tidak ada sertifikasi aktif di {{ monthLabel }}</option>
            <option v-for="c in d.logOptions" :key="c.id" :value="c.id">
              {{ c.name }} ({{ fmt(c.actualHoursLogged, 2) }}/{{ fmt(c.estimatedHours) }} j)
            </option>
          </select>
          <div class="flex gap-2">
            <input v-model="hours" type="number" step="0.25" min="0" max="24" inputmode="decimal" placeholder="Jam, mis. 1.5"
              class="input w-full md:w-32" @keyup.enter="log" />
            <button class="btn" :class="startedAt ? 'btn-warning' : 'btn-outline'" @click="toggleStopwatch">
              {{ startedAt ? '⏹ ' + elapsedText : '⏱ Start' }}
            </button>
            <button class="btn btn-primary" :disabled="busy" @click="log">Log</button>
          </div>
        </div>
      </div>
    </div>

    <!-- Scores -->
    <div class="grid grid-cols-1 md:grid-cols-3 gap-4">
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4">
          <div class="text-sm opacity-70">Skor Profil sekarang (dari yang Done)</div>
          <div class="text-4xl font-bold">{{ fmt(d.currentProfile.score) }}</div>
          <progress class="progress progress-primary" :value="d.currentProfile.score" max="100" />
          <div class="text-xs opacity-70">Area: {{ d.currentProfile.areas.join(', ') || '—' }}</div>
        </div>
      </div>
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4">
          <div class="text-sm opacity-70">Target {{ monthLabel }}</div>
          <div class="text-4xl font-bold">{{ fmt(d.targetProfile.score) }}</div>
          <progress class="progress progress-secondary" :value="d.currentProfile.score" :max="d.targetProfile.score" />
          <div class="text-xs opacity-70">
            {{ d.currentProfile.score >= d.targetProfile.score ? 'Target tercapai 🎉' : `Kurang ${fmt(d.targetProfile.score - d.currentProfile.score)} poin` }}
          </div>
        </div>
      </div>
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4">
          <div class="text-sm opacity-70">Jam minggu ini</div>
          <div class="text-4xl font-bold">{{ fmt(d.week.actualHours, 2) }} <span class="text-lg opacity-60">/ {{ fmt(d.week.targetHours) }} j</span></div>
          <progress class="progress progress-accent" :value="pct(d.week.actualHours, d.week.targetHours)" max="100" />
          <div class="text-xs opacity-70">Mulai {{ d.week.start }}</div>
        </div>
      </div>
    </div>

    <div class="grid md:grid-cols-2 gap-4">
      <!-- Today & tomorrow -->
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4 gap-3">
          <h2 class="font-semibold">Sprint hari ini & besok</h2>
          <p v-if="!d.days.length" class="opacity-60 text-sm">Tidak ada jadwal sprint.</p>
          <div v-for="s in d.days" :key="s.id" class="border border-base-300 rounded-box p-3 grid gap-2">
            <div class="flex items-center gap-2 flex-wrap">
              <span class="font-medium">{{ s.date === d.today ? 'Hari ini' : 'Besok' }} · {{ s.dayName }}</span>
              <span class="badge badge-sm" :class="statusBadge(s.status)">{{ s.status }}</span>
              <span class="text-sm opacity-70 ml-auto">{{ fmt(s.actualHours, 2) }}/{{ fmt(s.targetHours) }} j</span>
            </div>
            <p class="text-sm whitespace-pre-line">{{ s.taskSummary }}</p>
            <p v-if="s.linkedInAction" class="text-xs opacity-70 whitespace-pre-line">{{ s.linkedInAction }}</p>
            <p v-if="s.notes" class="text-xs italic opacity-60">{{ s.notes }}</p>
            <div class="flex gap-2" v-if="s.status !== 'Buffer'">
              <button class="btn btn-xs" :class="s.status === 'Done' ? 'btn-ghost' : 'btn-success'" @click="markDone(s)">
                {{ s.status === 'Done' ? 'Batal selesai' : '✓ Selesai' }}
              </button>
              <button v-if="s.status === 'Belum' && s.targetHours > 0" class="btn btn-xs btn-outline" @click="reschedule(s)">↪ Pindah ke Buffer</button>
            </div>
          </div>
        </div>
      </div>

      <!-- Top 5 -->
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4 gap-2">
          <h2 class="font-semibold">Top 5 prioritas</h2>
          <p v-if="!d.top5.length" class="opacity-60 text-sm">Semua sudah selesai 👏</p>
          <div v-for="c in d.top5" :key="c.id" class="flex items-center gap-3 py-1">
            <span class="badge badge-sm" :class="c.priority === 1 ? 'badge-error' : c.priority ? 'badge-warning' : 'badge-primary'">{{ c.priority ? 'P' + c.priority : '#' + c.rankFree }}</span>
            <div class="flex-1 min-w-0">
              <a v-if="c.url" :href="c.url" target="_blank" rel="noopener" class="link link-hover font-medium block truncate">{{ c.name }}</a>
              <span v-else class="font-medium block truncate">{{ c.name }}</span>
              <span class="text-xs opacity-70">{{ fmt(c.estimatedHours) }} j · Worth {{ c.worth }} · LinkedIn {{ c.linkedIn }}</span>
            </div>
            <span class="badge badge-sm" :class="statusBadge(c.status)">{{ c.status }}</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
