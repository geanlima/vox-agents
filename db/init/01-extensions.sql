-- Executado apenas na primeira inicializacao do volume.
-- pgvector e habilitado desde o inicio para evitar migration de extensao
-- quando a memoria vetorial entrar (Sprint 03/04).
CREATE EXTENSION IF NOT EXISTS vector;
CREATE EXTENSION IF NOT EXISTS pg_trgm;
