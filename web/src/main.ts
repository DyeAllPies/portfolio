import { createApp } from 'vue'
import { createRouter, createWebHashHistory } from 'vue-router'
import App from './App.vue'
import PatientList from './views/PatientList.vue'
import PatientResults from './views/PatientResults.vue'

const router = createRouter({
  history: createWebHashHistory(),
  routes: [
    { path: '/', name: 'patients', component: PatientList },
    { path: '/patients/:id', name: 'patient', component: PatientResults, props: true },
  ],
})

createApp(App).use(router).mount('#app')
