-- Schema v2 para o protocolo REAL do Warspear 13.7.2 (port do Python).
-- Substitui as tabelas legadas `accounts`/`characters` (estavam vazias);
-- demais tabelas de design (expbase, mob_templates...) sao mantidas.
--
-- Modelo (igual ao wsserver Python):
--   * accounts   = conta do MASTER (id vindo do C->S id=53 / session store)
--   * characters = LINHA DO JOGO; netid e o id usado no protocolo
--     (IDENT id=10, id=8, bootstrap, mobs usam 200000000+)
--
-- Fonte: F:\WS\WarspearServer\PORT_PLAN.md §3.

USE warspear;

DROP TABLE IF EXISTS characters;
DROP TABLE IF EXISTS accounts;

CREATE TABLE accounts (
  account_id INT UNSIGNED NOT NULL,       -- id vindo do master (seed)
  username   VARCHAR(64)  NOT NULL DEFAULT '',
  password   VARCHAR(128) NOT NULL DEFAULT '',
  email      VARCHAR(128) NOT NULL DEFAULT '',
  created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  last_login DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  banned     TINYINT(1)   NOT NULL DEFAULT 0,
  ban_reason VARCHAR(256) NOT NULL DEFAULT '',
  PRIMARY KEY (account_id),
  UNIQUE KEY idx_username (username)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE characters (
  netid       INT UNSIGNED NOT NULL,       -- ex. 7277065 (protocolo)
  account_id  INT UNSIGNED NULL,           -- NULL = sem vínculo (id=9 antes do master)
  name        VARCHAR(32)  NOT NULL,
  class_id    TINYINT UNSIGNED NOT NULL DEFAULT 1,  -- 1..20 (u8 do id=9)
  level       INT NOT NULL DEFAULT 1,
  xp          BIGINT NOT NULL DEFAULT 0,
  unk18       SMALLINT UNSIGNED NOT NULL DEFAULT 1, -- 2º u16 do id=9 (NÃO é classe)
  magic       VARBINARY(6)   NULL,         -- eco do id=9 no record
  appearance  VARBINARY(16)  NULL,
  promotion   TINYINT UNSIGNED NOT NULL DEFAULT 0,
  map_id      INT NOT NULL DEFAULT 0,
  x           INT NOT NULL DEFAULT 0,
  y           INT NOT NULL DEFAULT 0,
  gold        BIGINT NOT NULL DEFAULT 0,
  hp          INT NOT NULL DEFAULT 100,
  mp          INT NOT NULL DEFAULT 100,
  created_at  DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (netid),
  UNIQUE KEY idx_name (name),
  KEY idx_account (account_id),
  CONSTRAINT fk_char_account FOREIGN KEY (account_id)
    REFERENCES accounts(account_id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
