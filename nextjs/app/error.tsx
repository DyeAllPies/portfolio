'use client'

// The error's message is not shown: a production build hides it from the browser.
export default function GatewayError() {
  return (
    <section>
      <p role="alert">Could not load data from the gateway.</p>
      <button type="button" onClick={() => window.location.reload()}>
        Try again
      </button>
    </section>
  )
}
