<template>
  <header>
    <h1><RouterLink to="/">Lab results</RouterLink></h1>
    <p class="note">Synthetic data only</p>
  </header>
  <main>
    <RouterView />
  </main>
</template>

<style>
body { font-family: system-ui, sans-serif; margin: 0 auto; max-width: 60rem; padding: 1rem; }
table { border-collapse: collapse; width: 100%; }
th, td { text-align: left; padding: 0.35rem 0.6rem; border-bottom: 1px solid #ddd; }
.note { color: #666; margin: 0; }
</style>
