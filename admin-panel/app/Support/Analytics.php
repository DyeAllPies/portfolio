<?php

namespace App\Support;

final class Analytics
{
    /** The configured GA4 measurement id, or null when none is set or it is malformed. */
    public static function measurementId(): ?string
    {
        $id = config('services.analytics.ga4_id');

        return is_string($id) && preg_match('/^G-[A-Z0-9]{6,12}\z/', $id) === 1 ? $id : null;
    }
}
