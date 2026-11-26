-- Popula a tabela categories com o catálogo publicado (snapshot 1.0.0).
-- Idempotente: INSERT ... ON CONFLICT (code) faz upsert.
-- Remove a categoria TECH herdada da migration SeedInitialData, pois o snapshot 1.0.0 não tem mais ela.

BEGIN;

-- Finanças
INSERT INTO categories (code, name, description, enabled, department_id, version)
VALUES
    ('FIN',  U&'Financeiro',
     U&'Quest\00f5es financeiras: cobran\00e7as, pagamentos, estornos',
     TRUE, '22222222-2222-2222-2222-222222222222', 1)
ON CONFLICT (code) DO UPDATE
SET name          = EXCLUDED.name,
    description   = EXCLUDED.description,
    enabled       = EXCLUDED.enabled,
    department_id = EXCLUDED.department_id,
    version       = categories.version + 1;

-- Suporte Técnico
INSERT INTO categories (code, name, description, enabled, department_id, version)
VALUES
    ('SUP',  U&'Suporte T\00e9cnico',
     U&'Problemas de acesso: IAM, portal, aplicativo',
     TRUE, '11111111-1111-1111-1111-111111111111', 1)
ON CONFLICT (code) DO UPDATE
SET name          = EXCLUDED.name,
    description   = EXCLUDED.description,
    enabled       = EXCLUDED.enabled,
    department_id = EXCLUDED.department_id,
    version       = categories.version + 1;

-- Cancelamento
INSERT INTO categories (code, name, description, enabled, department_id, version)
VALUES
    ('CANC', U&'Cancelamento',
     U&'Cancelamento de produtos e servi\00e7os',
     TRUE, '33333333-3333-3333-3333-333333333333', 1)
ON CONFLICT (code) DO UPDATE
SET name          = EXCLUDED.name,
    description   = EXCLUDED.description,
    enabled       = EXCLUDED.enabled,
    department_id = EXCLUDED.department_id,
    version       = categories.version + 1;

-- Remove a categoria TECH que só existe da migration antiga e não está no snapshot 1.0.0.
DELETE FROM categories WHERE code = 'TECH';

COMMIT;

-- Conferência final
SELECT c.code, c.name, c.enabled, d.code AS department
FROM categories c
JOIN departments d ON d.id = c.department_id
ORDER BY c.code;