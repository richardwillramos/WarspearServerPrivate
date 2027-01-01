# Plano de Migração — Python (wsserver) → WarspearServer (C#)

**Objetivo:** deixar o `F:\WS\WarspearServer` operacional da mesma forma que o
`F:\WS\PrivateServer` (Python) está hoje: client 13.7.2 loga localmente, entra no
mundo, joga (movimento, combate, travessias), com **tudo neste projeto** —
servidor, mocks de login, redirect, banco **MySQL** e, futuramente, editores de
conta/char.

O Python (`F:\WS\PrivateServer`) vira apenas **referência** (é a fonte da verdade
do protocolo RE); após a migração ele pode ficar parado.

---

## 1. Arquitetura alvo

```
WarspearServer/
├── WarspearServer.sln
├── Warspear.Common/          # protocolo + dados + regras compartilhadas
│   ├── Protocol/Wire.cs          # varint LEB128, frames [id][size][payload],
│   │                             #   pacote id=492 (LZ4 block), builders
│   ├── Protocol/FrameSplitter.cs # TCP → frames completos
│   ├── Data/AccountStore.cs      # MySQL: accounts + characters
│   ├── Data/CharRecord.cs        # record id=6/id=63 (78+name_len)
│   ├── Data/SessionStore.cs      # vínculo IP → account_id (id=53 do master)
│   └── Net/ (Fresh.cs, Identity.cs)  # bootstrap híbrido + patch de identidade
├── Warspear.GameServer/      # TCP 15103: handshake, login, mundo, handlers, IA
│   ├── Core/GameServer.cs        # accept loop + world tick
│   ├── Core/Connection.cs        # máquina de estados (greeting→hello→mac→ident→mundo)
│   ├── Core/Keepalive.cs         # id=5 @1s, id=16+85/86 @8.2s
│   ├── Handlers/*.cs             # dispatch por id (12 cast, 7 transição, 8 walk…)
│   └── World/*.cs                # entities, IA, spawns, broadcasts
├── Warspear.Mocks/           # (novo) auth 9444, mux 9443, master 15104/15129,
│                             #   config 8443 — portes de tools/*.py
├── Warspear.DBServer/        # legado 3-tier (mantido, fora do caminho crítico)
├── Warspear.ServerGUI/       # WPF: sobe GameServer + Mocks, logs, status,
│                             #   (futuro) editor de conta/char
├── data/                     # config + blobs copiados do PrivateServer
│   ├── server_config.json    # portas, paths, mysql (lido, não hardcoded)
│   ├── bootstrap_login.bin   # template do mundo
│   ├── bootstrap_cls1..20.bin# herói oficial por classe
│   ├── spawns.json           # spawns manuais por triplet
│   ├── cast_table.json       # sequência oficial de resposta por skill
│   └── skills_by_class.json  # skills por classe (473)
└── redirect.bat              # hosts/portproxy do setup atual (atualizar)
```

**Banco:** MySQL/MariaDB local do XAMPP (127.0.0.1:3306, user `richard`, db
`warspear`). Schema v2 (§3). `DbHelper` passa a ler `data/server_config.json`.

---

## 2. Fases

| # | Fase | Critério de pronto |
|---|------|--------------------|
| 1 | **Codec** — Wire.cs (varint/frames/492/LZ4), FrameSplitter | teste byte-a-byte vs Python |
| 2 | **Login + bootstrap** — handshake, IDENT, criação id=9, MySQL store, Fresh.cs (bootstrap híbrido), keepalive | client entra no mundo sem crash (systemlog 0 ASSERT) |
| 3 | **Mundo** — entities do bootstrap, movimento (id=8/19), IA de mobs, broadcasts id=19, travessias id=7 | andar + travessia 3:122↔3:123 |
| 4 | **Combate** — id=12 (cast_table.json), id=20, dano id=55/427, morte 85/97/86, XP/level | matar mob sem erro |
| 5 | **Mocks em C#** — auth/mux/master/config (+ session store) | desligar os mocks Python e o client ainda loga |
| 6 | **Redirect/infra** — redirect.bat do setup atual (loopback 79.127.137.247, portproxy 443→9443, hosts), README | login do zero seguindo o README |
| 7 | **GUI + editores** — ServerGUI gerencia tudo (game+mocks+status), preparação para editor de conta/char | painel único funcional |

**Regra de teste (todas as fases):** parar o wsserver Python (porta 15103),
subir o C#, lançar o client (`warspear.exe` + `click_ws.py`), conferir
`Warspear_systemlog.txt` (0 `ASSERT`/`Cell isn't free`/`Access violation`) e o
log do servidor. Mocks Python podem continuar ativos até a Fase 5.

---

## 3. Schema MySQL (db `warspear`) — v2

Migração do `accounts.db` (SQLite) do Python. As tabelas atuais estão vazias.

```sql
-- conta do master (id oficial semeado, ex.: 19937415 / 20208303)
CREATE TABLE accounts (
  account_id INT UNSIGNED NOT NULL,      -- id vindo do master (C->S id=53)
  username   VARCHAR(64)  NOT NULL DEFAULT '',
  password   VARCHAR(128) NOT NULL DEFAULT '',
  email      VARCHAR(128) NOT NULL DEFAULT '',
  created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  last_login DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  banned     TINYINT(1)   NOT NULL DEFAULT 0,
  ban_reason VARCHAR(256) NOT NULL DEFAULT '',
  PRIMARY KEY (account_id), UNIQUE KEY idx_username (username)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- personagem = LINHA DO JOGO (netid é o id usado no protocolo)
CREATE TABLE characters (
  netid      INT UNSIGNED NOT NULL,       -- ex. 7277065 (IDENT/id=8/bootstrap)
  account_id INT UNSIGNED NULL,           -- NULL = ainda sem vínculo (id=9 antes do master)
  name       VARCHAR(32)  NOT NULL,
  class_id   TINYINT UNSIGNED NOT NULL DEFAULT 1,  -- 1..20 (u8 do id=9)
  level      INT NOT NULL DEFAULT 1,
  xp         BIGINT NOT NULL DEFAULT 0,
  unk18      SMALLINT UNSIGNED NOT NULL DEFAULT 1, -- 2º u16 do id=9 (NÃO é classe)
  magic      VARBINARY(6)   NULL,          -- eco do id=9 no record
  appearance VARBINARY(16)  NULL,
  promotion  TINYINT UNSIGNED NOT NULL DEFAULT 0,
  map_id INT NOT NULL DEFAULT 0, x INT NOT NULL DEFAULT 0, y INT NOT NULL DEFAULT 0,
  gold BIGINT NOT NULL DEFAULT 0, hp INT NOT NULL DEFAULT 100, mp INT NOT NULL DEFAULT 100,
  created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (netid), UNIQUE KEY idx_name (name), KEY idx_account (account_id),
  CONSTRAINT fk_char_account FOREIGN KEY (account_id)
    REFERENCES accounts(account_id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
```

- **netid** de personagens novos: faixa `7277055+` (mesma regra do Python,
  `_next_netid`), mobs usam `200000000+`.
- Migração: script `tools/migrate_sqlite_mysql.py` (lê `accounts.db`, insere em
  `accounts` distintos + `characters`).

---

## 4. Decisões já tomadas

- Porta **15103** (mesma do Python; alternar os dois, nunca ao mesmo tempo).
- **MySQL** (não SQLite) — XAMPP local; user `richard` já existe.
- `DBServer` (8050) mantido no solution mas **fora do caminho crítico**:
  GameServer + Mocks acessam o MySQL direto (precedente já existe no README).
- `session_accounts.json` continua como fonte do vínculo IP→account_id
  (compatível com o mock_master, seja ele Python ou C#).
- `WS_ID24='drop'` (sonda do id=24) vira **config** (`data/server_config.json`).
- NUNCA matar os 8 processos Python MCP (cheatengine/x64dbg/ghidra).

## 5. Referências de implementação (Python → C#)

| Python | C# |
|---|---|
| `wsserver/core/wire.py` | `Common/Protocol/Wire.cs` |
| `wsserver/core/codec.py` | `Common/Protocol/FrameSplitter.cs` |
| `wsserver/core/accounts.py` + `chars.py` | `Common/Data/AccountStore.cs` + `CharRecord.cs` |
| `wsserver/core/session_store.py` | `Common/Data/SessionStore.cs` |
| `wsserver/net/identity.py` | `Common/Net/Identity.cs` |
| `wsserver/net/fresh.py` | `Common/Net/Fresh.cs` |
| `wsserver/net/server.py` | `GameServer/Core/Connection.cs` + `GameServer.cs` |
| `wsserver/net/keepalive.py` | `GameServer/Core/Keepalive.cs` |
| `wsserver/net/handlers.py` | `GameServer/Handlers/*.cs` |
| `wsserver/net/world.py` | `GameServer/World/*.cs` |
| `tools/mock_auth.py` | `Warspear.Mocks/AuthMock.cs` |
| `tools/port443_mux.py` | `Warspear.Mocks/Mux443.cs` |
| `tools/mock_master.py` | `Warspear.Mocks/MasterMock.cs` |
| `tools/mock_config.py` | `Warspear.Mocks/ConfigMock.cs` |
