<script setup>
import { ref, onMounted } from 'vue'
import { api, toast, logout } from '../api'

const rows = ref([])
const oracle = ref(true)
const file = ref(null)
const result = ref(null)
const busy = ref(false)

async function load() {
  const all = await api('/config')
  rows.value = all.filter((r) => r.key !== 'IsOracleFree')
  oracle.value = all.find((r) => r.key === 'IsOracleFree')?.value !== 'false'
}

async function save() {
  const body = Object.fromEntries(rows.value.map((r) => [r.key, String(r.value).replace(',', '.')]))
  await api('/config', { method: 'PUT', body })
  toast('Bobot disimpan, skor dihitung ulang')
}

async function saveOracle() {
  await api('/config', { method: 'PUT', body: { IsOracleFree: String(oracle.value) } })
  toast(oracle.value ? 'Oracle gratis: item Oracle masuk roadmap' : 'Oracle berbayar: item Oracle gratis di-skip')
}

async function upload() {
  const f = file.value.files[0]
  if (!f) return toast('Pilih file .xlsx dulu', 'error')
  const form = new FormData()
  form.append('file', f)
  busy.value = true
  try {
    result.value = await api('/import/excel', { method: 'POST', form })
    toast('Import selesai')
    await load()
  } finally { busy.value = false }
}

async function exportXlsx() {
  const blob = await api('/export/excel', { blob: true })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `cert-sprint-backup-${new Date().toISOString().slice(0, 10)}.xlsx`
  a.click()
  URL.revokeObjectURL(a.href)
}

onMounted(load)
</script>

<template>
  <div class="grid gap-4 md:grid-cols-2">
    <div class="card bg-base-100 shadow-sm">
      <form class="card-body p-4 gap-3" @submit.prevent="save">
        <h2 class="font-semibold">Bobot skor</h2>
        <label v-for="r in rows" :key="r.key" class="grid gap-1">
          <span class="text-sm">{{ r.key }} <span class="opacity-60 text-xs">— {{ r.description }}</span></span>
          <input v-model="r.value" type="number" step="any" min="0" class="input w-full" required />
        </label>
        <button class="btn btn-primary">Simpan bobot</button>
      </form>
    </div>

    <div class="grid gap-4 content-start">
      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4 gap-3">
          <h2 class="font-semibold">Kebijakan Oracle</h2>
          <label class="flex items-center gap-3">
            <input v-model="oracle" type="checkbox" class="toggle toggle-primary" @change="saveOracle" />
            <span>Sertifikasi Oracle masih gratis</span>
          </label>
          <p class="text-xs opacity-70">Off = item Oracle gratis dianggap Skipped di roadmap & skor (status asli tidak diubah).</p>
        </div>
      </div>

      <div class="card bg-base-100 shadow-sm">
        <div class="card-body p-4 gap-3">
          <h2 class="font-semibold">Import / Export Excel</h2>
          <input ref="file" type="file" accept=".xlsx" class="file-input w-full" />
          <button class="btn btn-primary" :disabled="busy" @click="upload">
            <span v-if="busy" class="loading loading-spinner loading-sm" /> Import (upsert, aman diulang)
          </button>
          <div v-if="result" class="text-xs bg-base-200 rounded-box p-2">
            <div v-for="(n, k) in result.upserted" :key="k">{{ k }}: {{ n }}</div>
            <div v-for="w in result.warnings" :key="w" class="opacity-70">⚠ {{ w }}</div>
          </div>
          <button class="btn btn-outline" @click="exportXlsx">⬇ Export backup .xlsx</button>
        </div>
      </div>

      <button class="btn btn-ghost" @click="logout">Logout</button>
    </div>
  </div>
</template>
