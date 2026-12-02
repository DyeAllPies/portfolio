<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { gql } from '../graphql'
import { PATIENTS_QUERY, type Patient, type PatientsData } from '../queries'

const PAGE = 10
const patients = ref<Patient[]>([])
const totalCount = ref(0)
const hasNextPage = ref(false)
const endCursor = ref<string | null>(null)
const loading = ref(false)
const error = ref<string | null>(null)
const family = ref('')
let seq = 0

async function load(append: boolean) {
  if (append && loading.value) return
  const mine = ++seq
  loading.value = true
  error.value = null
  try {
    const data = await gql<PatientsData>(PATIENTS_QUERY, {
      first: PAGE,
      after: append ? endCursor.value : null,
      family: family.value.trim() || null,
    })
    if (mine !== seq) return
    const c = data.patients
    patients.value = append ? [...patients.value, ...c.nodes] : c.nodes
    totalCount.value = c.totalCount
    hasNextPage.value = c.pageInfo.hasNextPage
    endCursor.value = c.pageInfo.endCursor
  } catch (e) {
    if (mine !== seq) return
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    if (mine === seq) loading.value = false
  }
}

onMounted(() => load(false))
watch(family, () => load(false))
</script>

<template>
  <section>
    <h2>Patients</h2>
    <form @submit.prevent="load(false)">
      <label>
        Family name
        <input v-model="family" type="search" data-testid="family-filter" />
      </label>
    </form>
    <p v-if="error" role="alert" class="error">{{ error }}</p>
    <p v-if="loading && patients.length === 0">Loading…</p>
    <p v-else-if="!error && patients.length === 0">No patients found.</p>
    <table v-if="patients.length > 0">
      <thead>
        <tr><th>Family</th><th>Given</th><th>MRN</th><th>Born</th><th>Gender</th><th></th></tr>
      </thead>
      <tbody>
        <tr v-for="p in patients" :key="p.id" data-testid="patient-row">
          <td>{{ p.family }}</td>
          <td>{{ p.given }}</td>
          <td>{{ p.mrn }}</td>
          <td>{{ p.birthDate }}</td>
          <td>{{ p.gender }}</td>
          <td><RouterLink :to="{ name: 'patient', params: { id: p.id } }">Results</RouterLink></td>
        </tr>
      </tbody>
    </table>
    <p>Total: {{ totalCount }}</p>
    <button v-if="hasNextPage" type="button" :disabled="loading" @click="load(true)">Load more</button>
    <p v-if="loading && patients.length > 0">Loading…</p>
  </section>
</template>

<style scoped>
.error { color: #b00020; }
form { margin-bottom: 1rem; }
</style>
