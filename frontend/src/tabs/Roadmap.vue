<script setup>
import { ref, onMounted } from 'vue'
import { api, toast, fmt, statusBadge } from '../api'

const data = ref(null)
const VOUCHER_STATUSES = ['Belum', 'Proses', 'Selesai', 'Skip']
const load = async () => (data.value = await api('/roadmap'))

async function nextStatus(item) {
  const r = await api(`/certs/${item.cert.id}/next-status`, { method: 'POST' })
  item.cert = r.cert
  toast(`${r.cert.status} · Skor profil ${fmt(r.currentProfile.score)}`)
}
async function toggleSkip(item) {
  await api(`/plans/${item.id}`, { method: 'PUT', body: { isSkipped: !item.isSkipped } })
  await load()
}
async function saveMilestone(m) {
  const r = await api(`/linkedin/${m.id}`, { method: 'PUT', body: { headlineDone: m.headlineDone, postDone: m.postDone, repoDone: m.repoDone } })
  m.isDone = r.isDone
}
async function saveVoucher(v) {
  await api(`/vouchers/${v.id}`, { method: 'PUT', body: { status: v.status } })
  toast('Voucher diperbarui')
}

onMounted(load)
</script>

<template>
  <div v-if="!data" class="flex justify-center p-10"><span class="loading loading-spinner loading-lg" /></div>
  <div v-else class="grid gap-4">
    <div class="grid gap-2">
      <div v-for="(m, i) in data.months" :key="m.monthIndex" class="collapse collapse-arrow bg-base-100 shadow-sm">
        <input type="checkbox" :checked="i === 0" />
        <div class="collapse-title flex flex-wrap items-center gap-2 pr-10">
          <span class="font-semibold">{{ m.label }}</span>
          <span class="text-sm opacity-70">{{ m.period }}</span>
          <span class="badge badge-primary badge-sm ml-auto">Target {{ fmt(m.targetProfile.score) }}</span>
          <span v-if="m.linkedIn?.isDone" class="badge badge-success badge-sm">LinkedIn ✓</span>
        </div>
        <div class="collapse-content grid gap-4">
          <div class="grid gap-1">
            <div v-for="it in m.items" :key="it.id" class="flex items-center gap-2 py-1 border-b border-base-200 last:border-0"
              :class="{ 'opacity-50': it.skippedEffective }">
              <div class="flex-1 min-w-0">
                <a v-if="it.cert.url" :href="it.cert.url" target="_blank" rel="noopener" class="link link-hover text-sm font-medium">{{ it.cert.name }}</a>
                <span v-else class="text-sm font-medium">{{ it.cert.name }}</span>
                <div class="text-xs opacity-70">
                  {{ it.weekLabel }} · {{ fmt(it.plannedHours) }} j · LinkedIn {{ it.cert.linkedIn }}
                  <template v-if="it.primaryArea"> · {{ it.primaryArea }}<template v-if="it.secondaryArea"> / {{ it.secondaryArea }}</template></template>
                </div>
              </div>
              <button class="btn btn-xs btn-ghost" :title="it.isSkipped ? 'Masukkan lagi ke rencana' : 'Skip dari rencana'" @click="toggleSkip(it)">
                {{ it.isSkipped ? '↺' : 'Skip' }}
              </button>
              <button class="badge badge-sm cursor-pointer" :class="statusBadge(it.cert.effectiveStatus)" @click="nextStatus(it)">
                {{ it.cert.effectiveStatus }}
              </button>
            </div>
          </div>

          <div v-if="m.linkedIn" class="bg-base-200 rounded-box p-3 grid gap-2 text-sm">
            <div v-if="m.linkedIn.learningFocus"><span class="font-semibold">Fokus:</span> {{ m.linkedIn.learningFocus }}</div>
            <label class="flex gap-2 items-start">
              <input v-model="m.linkedIn.headlineDone" type="checkbox" class="checkbox checkbox-sm mt-0.5" @change="saveMilestone(m.linkedIn)" />
              <span><span class="font-semibold">Headline / profil:</span> {{ m.linkedIn.headlineDraft }}</span>
            </label>
            <label class="flex gap-2 items-start">
              <input v-model="m.linkedIn.postDone" type="checkbox" class="checkbox checkbox-sm mt-0.5" @change="saveMilestone(m.linkedIn)" />
              <span><span class="font-semibold">Post:</span> {{ m.linkedIn.postIdea }}</span>
            </label>
            <label class="flex gap-2 items-start">
              <input v-model="m.linkedIn.repoDone" type="checkbox" class="checkbox checkbox-sm mt-0.5" @change="saveMilestone(m.linkedIn)" />
              <span><span class="font-semibold">GitHub:</span> {{ m.linkedIn.githubRepoTarget }}</span>
            </label>
            <div v-if="m.linkedIn.voucherAction && m.linkedIn.voucherAction !== '—'" class="opacity-80">
              <span class="font-semibold">Voucher:</span> {{ m.linkedIn.voucherAction }}
            </div>
          </div>
        </div>
      </div>
    </div>

    <div class="card bg-base-100 shadow-sm">
      <div class="card-body p-4 gap-2">
        <h2 class="font-semibold">Voucher & Sponsor</h2>
        <div v-for="v in data.vouchers" :key="v.id" class="border-b border-base-200 last:border-0 py-2 grid gap-1">
          <div class="flex flex-wrap items-center gap-2">
            <a v-if="v.link" :href="v.link" target="_blank" rel="noopener" class="link link-hover font-medium text-sm">{{ v.programName }}</a>
            <span v-else class="font-medium text-sm">{{ v.programName }}</span>
            <span class="badge badge-sm badge-outline">{{ v.priority }}</span>
            <select v-model="v.status" class="select select-xs w-28 ml-auto" @change="saveVoucher(v)">
              <option v-for="s in VOUCHER_STATUSES" :key="s">{{ s }}</option>
            </select>
          </div>
          <div class="text-xs opacity-70">{{ v.vendor }} · {{ v.benefit }} · {{ v.windowPeriod }} · {{ v.targetMonth }} · Target: {{ v.targetCert }}</div>
          <div class="text-xs">{{ v.actionRequired }}</div>
        </div>
      </div>
    </div>
  </div>
</template>
