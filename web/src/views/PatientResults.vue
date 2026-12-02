<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { gql } from '../graphql'
import {
  OBSERVATIONS_QUERY,
  PATIENT_QUERY,
  type Observation,
  type ObservationsData,
  type Patient,
  type PatientData,
} from '../queries'

const props = defineProps<{ id: string }>()
const patient = ref<Patient | null>(null)
const observations = ref<Observation[]>([])
const PAGE = 50
const totalCount = ref(0)
const hasNextPage = ref(false)
const endCursor = ref<string | null>(null)
const loadingMore = ref(false)
const abnormalOnly = ref(false)
const loading = ref(true)
const error = ref<string | null>(null)
let seq = 0

async function load() {
  const mine = ++seq
  loading.value = true
  loadingMore.value = false
  error.value = null
  try {
    const [p, o] = await Promise.all([
      gql<PatientData>(PATIENT_QUERY, { id: props.id }),
      gql<ObservationsData>(OBSERVATIONS_QUERY, {
        patientId: props.id,
        abnormalOnly: abnormalOnly.value,
        first: PAGE,
        after: null,
      }),
    ])
    if (mine !== seq) return
    patient.value = p.patient
    applyPage(o.observations, false)
  } catch (e) {
    if (mine !== seq) return
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    if (mine === seq) loading.value = false
  }
}

function applyPage(c: ObservationsData['observations'], append: boolean) {
  observations.value = append ? [...observations.value, ...c.nodes] : c.nodes
  totalCount.value = c.totalCount
  hasNextPage.value = c.pageInfo.hasNextPage
  endCursor.value = c.pageInfo.endCursor
}

async function loadObservations(append = false) {
  if (append && loadingMore.value) return
  const mine = ++seq
  error.value = null
  if (append) loadingMore.value = true
  try {
    const o = await gql<ObservationsData>(OBSERVATIONS_QUERY, {
      patientId: props.id,
      abnormalOnly: abnormalOnly.value,
      first: PAGE,
      after: append ? endCursor.value : null,
    })
    if (mine !== seq) return
    applyPage(o.observations, append)
  } catch (e) {
    if (mine !== seq) return
    error.value = e instanceof Error ? e.message : String(e)
  } finally {
    if (mine === seq) loadingMore.value = false
  }
}

onMounted(load)
watch(() => props.id, load)
watch(abnormalOnly, () => loadObservations(false))
</script>

<template>
  <section>
    <p><RouterLink to="/">Back to patients</RouterLink></p>
    <p v-if="error" role="alert" class="error">{{ error }}</p>
    <p v-if="loading">Loading…</p>
    <p v-else-if="!patient && !error">Patient not found</p>
    <template v-else-if="patient">
      <h2>{{ patient.given }} {{ patient.family }}</h2>
      <p class="muted">MRN {{ patient.mrn }} · born {{ patient.birthDate }} · {{ patient.gender }}</p>
      <label>
        <input v-model="abnormalOnly" type="checkbox" data-testid="abnormal-only" />
        Abnormal only
      </label>
      <p v-if="observations.length === 0">No results for this patient.</p>
      <table v-else>
        <thead>
          <tr><th>Test</th><th>Code</th><th>Result</th><th>Reference</th><th>Flag</th><th>Status</th><th>Time</th></tr>
        </thead>
        <tbody>
          <tr
            v-for="o in observations"
            :key="o.id"
            data-testid="result-row"
            :class="{ abnormal: o.abnormal }"
          >
            <td>{{ o.display }}</td>
            <td class="muted">{{ o.code }}</td>
            <td>{{ o.value }} {{ o.unit }}</td>
            <td class="muted">{{ o.referenceRange }}</td>
            <td>
              <span v-if="o.abnormal" class="badge" data-testid="flag">{{ o.flag }} abnormal</span>
            </td>
            <td>{{ o.status }}</td>
            <td class="muted">{{ o.effective }}</td>
          </tr>
        </tbody>
      </table>
      <p>Total: {{ totalCount }}</p>
      <button v-if="hasNextPage" type="button" :disabled="loadingMore" @click="loadObservations(true)">
        Load more
      </button>
    </template>
  </section>
</template>

<style scoped>
.error { color: #b00020; }
.muted { color: #666; }
tr.abnormal { background: #fdecea; color: #8a1c10; }
.badge { font-weight: bold; border: 1px solid #b00020; border-radius: 3px; padding: 0 0.3rem; }
</style>
