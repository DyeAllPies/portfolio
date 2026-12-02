<?php

namespace Tests\Feature;

use App\Models\User;
use Illuminate\Database\QueryException;
use Illuminate\Foundation\Testing\RefreshDatabase;
use Illuminate\Support\Facades\DB;
use Illuminate\Support\Facades\Schema;
use Tests\TestCase;

/**
 * Runs the real migrations. It uses SQLite by default and MySQL 8 in CI,
 * where the `test-mysql` job sets DB_CONNECTION=mysql.
 */
class DatabaseTest extends TestCase
{
    use RefreshDatabase;

    public function test_connection_is_the_one_the_run_asked_for(): void
    {
        $this->assertSame(getenv('DB_CONNECTION') ?: 'sqlite', DB::connection()->getDriverName());
    }

    public function test_migrations_create_the_panel_tables(): void
    {
        foreach (['users', 'sessions', 'cache', 'jobs'] as $table) {
            $this->assertTrue(Schema::hasTable($table), "missing table {$table}");
        }
    }

    public function test_user_email_is_unique(): void
    {
        User::factory()->create(['email' => 'a@example.test']);

        $this->expectException(QueryException::class);

        User::factory()->create(['email' => 'a@example.test']);
    }
}
