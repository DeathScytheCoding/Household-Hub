\getenv app_password DB_APP_PASSWORD

SELECT format(
    'CREATE ROLE householdhub_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD %L',
    :'app_password'
)
WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'householdhub_app')
\gexec

ALTER ROLE householdhub_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD :'app_password';
GRANT CONNECT ON DATABASE householdhub TO householdhub_app;
CREATE SCHEMA IF NOT EXISTS householdhub AUTHORIZATION householdhub;
GRANT USAGE ON SCHEMA householdhub TO householdhub_app;
ALTER ROLE householdhub_app IN DATABASE householdhub SET search_path = householdhub;
ALTER DEFAULT PRIVILEGES FOR ROLE householdhub IN SCHEMA householdhub
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO householdhub_app;
ALTER DEFAULT PRIVILEGES FOR ROLE householdhub IN SCHEMA householdhub
    GRANT USAGE, SELECT ON SEQUENCES TO householdhub_app;
