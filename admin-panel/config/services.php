<?php

return [

    /*
    |--------------------------------------------------------------------------
    | Third Party Services
    |--------------------------------------------------------------------------
    |
    | This file is for storing the credentials for third party services such
    | as Resend, Postmark, AWS, and more. This file provides the de facto
    | location for this type of information, allowing packages to have
    | a conventional file to locate the various service credentials.
    |
    */

    'postmark' => [
        'key' => env('POSTMARK_API_KEY'),
    ],

    'resend' => [
        'key' => env('RESEND_API_KEY'),
    ],

    'ses' => [
        'key' => env('AWS_ACCESS_KEY_ID'),
        'secret' => env('AWS_SECRET_ACCESS_KEY'),
        'region' => env('AWS_DEFAULT_REGION', 'us-east-1'),
    ],

    'slack' => [
        'notifications' => [
            'bot_user_oauth_token' => env('SLACK_BOT_USER_OAUTH_TOKEN'),
            'channel' => env('SLACK_BOT_USER_DEFAULT_CHANNEL'),
        ],
    ],

    'turnaround' => [
        // The served turnaround-risk model (ml/turnaround/ in this repository).
        'url' => env('TURNAROUND_URL', 'http://localhost:8100'),
    ],

    'analytics' => [
        // GA4 measurement id (G-XXXXXXXX). Empty: no banner, no script, nothing sent.
        'ga4_id' => env('GA4_MEASUREMENT_ID'),
    ],

    'gateway' => [
        // The lab gateway's base URL (gateway/ in this repository).
        'url' => env('GATEWAY_URL', 'http://localhost:8080'),
    ],

];
