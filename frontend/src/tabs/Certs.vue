<script setup>
import { ref, computed, onMounted } from 'vue'
import { api, toast, fmt, statusBadge } from '../api'

const STATUSES = ['Belum', 'InProgress', 'Done', 'Skipped', 'Retired']
const certs = ref([])
const q = ref('')
const cost = ref('')
const category = ref('')
const status = ref('')
const provider = ref('')
const prio = ref('')
const PRIO = { 1: 'P1 Kebut', 2: 'P2 Berikutnya', 3: 'P3 Nanti' }
const dialog = ref(null)
const form = ref({})

const categories = computed(() => [...new Set(certs.value.map((c) => c.category).filter(Boolean))].sort())
const providers = computed(() => [...new Set(certs.value.map((c) => c.provider).filter(Boolean))].sort())
const rows = computed(() => {
  const s = q.value.trim().toLowerCase()
  return certs.value.filter((c) =>
    (!s || `${c.name} ${c.provider} ${c.category}`.toLowerCase().includes(s)) &&
    (!cost.value || (cost.value === 'free') === c.isFree) &&
    (!category.value || c.category === category.value) &&
    (!provider.value || c.provider === provider.value) &&
    (!status.value || c.effectiveStatus === status.value) &&
    (!prio.value || (prio.value === 'any' ? c.priority > 0 : String(c.priority) === prio.value)))
})

const load = async () => (certs.value = await api('/certs'))

async function nextStatus(c) {
  const r = await api(`/certs/${c.id}/next-status`, { method: 'POST' })
  Object.assign(c, r.cert)
  toast(`${c.status} · Skor profil ${fmt(r.currentProfile.score)}`)
}

const blank = () => ({
  name: '', category: '', provider: '', url: '', credentialType: '', costText: 'Gratis', costFactor: 1, estimatedHours: 1,
  credentialValue: 3, relevance: 3, expiryRisk: 0, recruiterDemand: 3, verificationFactor: 0.6, status: 'Belum', priority: 0, whyWorth: '', notes: '',
})
function open(c) {
  form.value = c ? { ...c } : blank()
  dialog.value.showModal()
}
async function save() {
  const body = { ...form.value }
  for (const k of ['costFactor', 'estimatedHours', 'credentialValue', 'relevance', 'expiryRisk', 'recruiterDemand', 'verificationFactor', 'priority']) body[k] = Number(body[k])
  await api(form.value.id ? `/certs/${form.value.id}` : '/certs', { method: form.value.id ? 'PUT' : 'POST', body })
  dialog.value.close()
  toast('Tersimpan')
  await load()
}
async function remove() {
  if (!confirm(`Hapus "${form.value.name}"? Rencana bulanan terkait ikut terhapus.`)) return
  await api(`/certs/${form.value.id}`, { method: 'DELETE' })
  dialog.value.close()
  await load()
}

onMounted(load)
</script>

<template>
  <div class="grid gap-4">
    <div class="flex flex-col md:flex-row gap-2">
      <input v-model="q" type="search" class="input w-full md:flex-1" placeholder="Cari nama / provider…" />
      <div class="grid grid-cols-2 md:flex gap-2">
        <select v-model="cost" class="select w-full md:w-auto min-w-0"><option value="">Semua biaya</option><option value="free">Gratis</option><option value="paid">Berbayar</option></select>
        <select v-model="category" class="select w-full md:w-auto min-w-0"><option value="">Semua kategori</option><option v-for="k in categories" :key="k">{{ k }}</option></select>
        <select v-model="provider" class="select w-full md:w-auto min-w-0"><option value="">Semua provider</option><option v-for="k in providers" :key="k">{{ k }}</option></select>
        <select v-model="status" class="select w-full md:w-auto min-w-0"><option value="">Semua status</option><option v-for="s in STATUSES" :key="s">{{ s }}</option></select>
        <select v-model="prio" class="select w-full md:w-auto min-w-0"><option value="">Semua prioritas</option><option value="any">Ada prioritas</option><option v-for="(l, k) in PRIO" :key="k" :value="k">{{ l }}</option></select>
      </div>
      <button class="btn btn-primary" @click="open()">+ Tambah</button>
    </div>
    <div class="text-sm opacity-70">{{ rows.length }} dari {{ certs.length }} sertifikasi</div>

    <div class="grid gap-2">
      <div v-for="c in rows" :key="c.id" class="card bg-base-100 shadow-sm">
        <div class="card-body p-3 md:flex-row md:items-center gap-2">
          <div class="flex-1 min-w-0">
            <div class="flex items-center gap-2 flex-wrap">
              <a v-if="c.url" :href="c.url" target="_blank" rel="noopener" class="link link-hover font-medium">{{ c.name }}</a>
              <span v-else class="font-medium">{{ c.name }}</span>
              <span v-if="c.priority" class="badge badge-sm" :class="c.priority === 1 ? 'badge-error' : c.priority === 2 ? 'badge-warning' : 'badge-ghost'">{{ PRIO[c.priority] }}</span>
              <span class="badge badge-sm" :class="c.isFree ? 'badge-success badge-outline' : 'badge-warning badge-outline'">{{ c.isFree ? 'Gratis' : c.costText || 'Berbayar' }}</span>
            </div>
            <div class="text-xs opacity-70">
              {{ c.category }} · {{ c.provider }} · {{ fmt(c.actualHoursLogged, 2) }}/{{ fmt(c.estimatedHours) }} j · {{ c.recommendation }}
            </div>
          </div>
          <div class="flex items-center gap-2">
            <span class="badge badge-ghost" title="Skor Worth">W {{ c.worth }}</span>
            <span class="badge badge-ghost" title="Skor LinkedIn">in {{ c.linkedIn }}</span>
            <button class="badge cursor-pointer" :class="statusBadge(c.effectiveStatus)" title="Klik: Belum → InProgress → Done" @click="nextStatus(c)">
              {{ c.effectiveStatus }}
            </button>
            <button class="btn btn-xs btn-ghost" @click="open(c)">Edit</button>
          </div>
        </div>
      </div>
    </div>

    <dialog ref="dialog" class="modal modal-bottom sm:modal-middle">
      <form class="modal-box grid gap-3 max-w-2xl" @submit.prevent="save">
        <h3 class="font-bold text-lg">{{ form.id ? 'Edit' : 'Tambah' }} sertifikasi</h3>
        <label class="floating-label"><span>Nama</span><input v-model="form.name" class="input w-full" placeholder="Nama" required maxlength="255" /></label>
        <div class="grid grid-cols-2 gap-3">
          <label class="floating-label"><span>Kategori</span><input v-model="form.category" class="input w-full" placeholder="Kategori" list="cats" /></label>
          <label class="floating-label"><span>Provider</span><input v-model="form.provider" class="input w-full" placeholder="Provider" /></label>
          <label class="floating-label col-span-2"><span>Link</span><input v-model="form.url" type="url" class="input w-full" placeholder="https://…" /></label>
          <label class="floating-label"><span>Kredensial</span><input v-model="form.credentialType" class="input w-full" placeholder="Kredensial" /></label>
          <label class="floating-label"><span>Biaya (teks)</span><input v-model="form.costText" class="input w-full" placeholder="Biaya" /></label>
          <label class="floating-label"><span>Faktor Biaya (1 gratis, 0.5 murah, 0.3 mahal)</span><input v-model="form.costFactor" type="number" step="0.1" min="0" max="1" class="input w-full" required /></label>
          <label class="floating-label"><span>Estimasi jam</span><input v-model="form.estimatedHours" type="number" step="0.25" min="0.25" class="input w-full" required /></label>
          <label class="floating-label"><span>Nilai Kredensial (1-5)</span><input v-model="form.credentialValue" type="number" min="1" max="5" class="input w-full" required /></label>
          <label class="floating-label"><span>Relevansi (1-5)</span><input v-model="form.relevance" type="number" min="1" max="5" class="input w-full" required /></label>
          <label class="floating-label"><span>Risiko Hilang (0-5)</span><input v-model="form.expiryRisk" type="number" min="0" max="5" class="input w-full" required /></label>
          <label class="floating-label"><span>Demand Recruiter (1-5)</span><input v-model="form.recruiterDemand" type="number" min="1" max="5" class="input w-full" required /></label>
          <label class="floating-label"><span>Verifikasi (0-1)</span><input v-model="form.verificationFactor" type="number" step="0.1" min="0" max="1" class="input w-full" required /></label>
          <label class="floating-label"><span>Status</span><select v-model="form.status" class="select w-full"><option v-for="s in STATUSES" :key="s">{{ s }}</option></select></label>
          <label class="floating-label"><span>Prioritas</span><select v-model.number="form.priority" class="select w-full"><option :value="0">Tanpa prioritas</option><option v-for="(l, k) in PRIO" :key="k" :value="Number(k)">{{ l }}</option></select></label>
        </div>
        <textarea v-model="form.whyWorth" class="textarea w-full" placeholder="Kenapa worth" rows="2" />
        <textarea v-model="form.notes" class="textarea w-full" placeholder="Catatan" rows="2" />
        <datalist id="cats"><option v-for="k in categories" :key="k" :value="k" /></datalist>
        <div class="modal-action">
          <button v-if="form.id" type="button" class="btn btn-error btn-outline mr-auto" @click="remove">Hapus</button>
          <button type="button" class="btn" @click="dialog.close()">Batal</button>
          <button class="btn btn-primary">Simpan</button>
        </div>
      </form>
      <form method="dialog" class="modal-backdrop"><button>close</button></form>
    </dialog>
  </div>
</template>
