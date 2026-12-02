<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    <title>@yield('title', 'Results') · {{ config('app.name') }}</title>
    <style>
        :root { --ink:#1f2933; --muted:#616e7c; --line:#e4e7eb; --bg:#f7f8fa; --accent:#0b6e99; --warn:#b42318; --warn-bg:#fef3f2; }
        * { box-sizing: border-box; }
        body { margin:0; font:15px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif; color:var(--ink); background:var(--bg); }
        header { background:#fff; border-bottom:1px solid var(--line); }
        header .wrap { display:flex; gap:1.5rem; align-items:center; }
        header a { color:var(--ink); text-decoration:none; font-weight:600; }
        header nav a { font-weight:500; color:var(--muted); }
        .wrap { max-width:960px; margin:0 auto; padding:1rem 1.25rem; }
        .banner { font-size:13px; color:var(--muted); }
        table { width:100%; border-collapse:collapse; background:#fff; border:1px solid var(--line); }
        th, td { text-align:left; padding:.55rem .75rem; border-bottom:1px solid var(--line); }
        th { font-size:12px; text-transform:uppercase; letter-spacing:.04em; color:var(--muted); }
        td.num { font-variant-numeric: tabular-nums; }
        tr.abnormal td { background:var(--warn-bg); }
        .flag { display:inline-block; min-width:1.8em; text-align:center; border-radius:4px; font-weight:700; font-size:12px; padding:0 .3em; }
        .flag.abn { background:var(--warn); color:#fff; }
        .muted { color:var(--muted); }
        .notice { padding:.6rem .8rem; border-radius:6px; margin-bottom:1rem; background:#ecfdf3; }
        .errors { padding:.6rem .8rem; border-radius:6px; margin-bottom:1rem; background:var(--warn-bg); color:var(--warn); }
        textarea { width:100%; min-height:16rem; font:13px/1.4 ui-monospace, Consolas, monospace; }
        [hidden]{display:none!important}
        .consent{position:fixed;left:0;right:0;bottom:0;display:flex;gap:.75rem;align-items:center;flex-wrap:wrap;padding:.75rem 1.25rem;background:#fff;border-top:1px solid var(--line)}
        button.secondary{background:#fff;color:var(--ink);border:1px solid var(--line)}
        form[data-variant="B"]{display:flex;flex-direction:column-reverse;gap:.5rem}
        form[data-variant="B"] p{margin:0}
        button { background:var(--accent); color:#fff; border:0; border-radius:6px; padding:.5rem 1rem; font-weight:600; cursor:pointer; }
    </style>
</head>
<body>
<header>
    <div class="wrap">
        <a href="{{ route('patients.index') }}">{{ config('app.name') }}</a>
        <nav><a href="{{ route('patients.index') }}">Patients</a> · <a href="{{ route('upload.create') }}">Send HL7 message</a> · <a href="{{ route('risk.create') }}">Turnaround risk</a></nav>
    </div>
</header>
<main class="wrap">
    <p class="banner">Demo: every patient and result shown here is synthetic.</p>
    @if (session('status'))
        <div class="notice">{{ session('status') }}</div>
    @endif
    @yield('content')
</main>
@include('partials.analytics', ['ga4Id' => \App\Support\Analytics::measurementId(), 'events' => array_merge(session('analytics', []), $analyticsEvents ?? [])])
</body>
</html>
