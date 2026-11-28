<script setup>
import { ref, watch } from 'vue'
import { session, login, api } from './api'
import Dashboard from './tabs/Dashboard.vue'
import Certs from './tabs/Certs.vue'
import Roadmap from './tabs/Roadmap.vue'
import Settings from './tabs/Settings.vue'

const tabs = [
  { id: 'dashboard', label: 'Dashboard', icon: '🏠', comp: Dashboard },
  { id: 'certs', label: 'Sertifikasi', icon: '🎓', comp: Certs },
  { id: 'roadmap', label: 'Roadmap', icon: '🗺️', comp: Roadmap },
  { id: 'settings', label: 'Settings', icon: '⚙️', comp: Settings },
]
const tab = ref(localStorage.getItem('certsprint.tab') || 'dashboard')
watch(tab, (t) => localStorage.setItem('certsprint.tab', t))

const pw = ref('')
const loginError = ref('')
async function submit() {
  loginError.value = ''
  login(pw.value)
  try { await api('/auth/check', { method: 'POST' }) } catch { loginError.value = 'Password salah' }
}
</script>

<template>
  <div v-if="!session.password" class="min-h-screen grid place-items-center bg-base-200 p-4">
    <form class="card bg-base-100 w-full max-w-sm shadow" @submit.prevent="submit">
      <div class="card-body gap-4">
        <h1 class="card-title text-2xl">Cert Sprint</h1>
        <input v-model="pw" type="password" class="input w-full" placeholder="Password" autofocus required />
        <p v-if="loginError" class="text-error text-sm">{{ loginError }}</p>
        <button class="btn btn-primary">Masuk</button>
      </div>
    </form>
  </div>

  <div v-else class="min-h-screen bg-base-200 pb-20 md:pb-6">
    <header class="navbar bg-base-100 shadow-sm sticky top-0 z-10 px-4">
      <span class="font-bold text-lg flex-1">Cert Sprint</span>
      <div class="hidden md:flex gap-1">
        <button v-for="t in tabs" :key="t.id" class="btn btn-sm" :class="tab === t.id ? 'btn-primary' : 'btn-ghost'" @click="tab = t.id">
          {{ t.icon }} {{ t.label }}
        </button>
      </div>
    </header>

    <main class="max-w-6xl mx-auto p-4">
      <component :is="tabs.find((t) => t.id === tab).comp" :key="tab" />
    </main>

    <nav class="dock md:hidden bg-base-100">
      <button v-for="t in tabs" :key="t.id" :class="{ 'dock-active': tab === t.id }" @click="tab = t.id">
        <span class="text-lg">{{ t.icon }}</span>
        <span class="dock-label">{{ t.label }}</span>
      </button>
    </nav>

    <div v-if="session.toast" class="toast toast-top toast-center z-50">
      <div class="alert" :class="session.toast.type === 'error' ? 'alert-error' : 'alert-success'">{{ session.toast.msg }}</div>
    </div>
  </div>
</template>
