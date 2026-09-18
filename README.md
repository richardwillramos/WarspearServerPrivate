# WarspearServer - Private Server Emulator

Emulador de server privado para Warspear Online, inspirado na arquitetura do WYD (With Your Destiny) / Projeto Thyra.

---

## Sumario

1. [Arquitetura Geral](#1-arquitetura-geral)
2. [Estrutura de Pastas](#2-estrutura-de-pastas)
3. [Componentes do Sistema](#3-componentes-do-sistema)
4. [Comunicacao entre Servidores (TMSrv <-> DBSrv)](#4-comunicacao-entre-servidores)
5. [Banco de Dados (MySQL)](#5-banco-de-dados-mysql)
6. [Arquivos Binarios do Jogo](#6-arquivos-binarios-do-jogo)
7. [Protocolo de Rede (Client <-> GameServer)](#7-protocolo-de-rede)
8. [Fluxo de Conexao do Cliente](#8-fluxo-de-conexao-do-cliente)
9. [Sistemas de Jogo](#9-sistemas-de-jogo)
10. [Comparacao com WYD/Thyra](#10-comparacao-com-wydthyra)
11. [Configuracao](#11-configuracao)
12. [Compilacao e Execucao](#12-compilacao-e-execucao)
13. [TODO / Melhorias Futuras](#13-todo--melhorias-futuras)

---

## 1. Arquitetura Geral

O projeto segue o modelo classico de MMORPG privado com **separacao entre GameServer (TMSrv) e DatabaseServer (DBSrv)**, identico ao padrao do WYD.

```
┌─────────────────────────┐      TCP/JSON (porta 8050)      ┌─────────────────────────┐
│   GameServer (TMSrv)    │ ──────────────────────────────> │   DBServer (DBSrv)      │
│   porta 15103           │ <──── respostas JSON ────────── │   porta 8050            │
│                         │                                  │                         │
│  - Protocolo binario    │       Conexao direta MySQL       │  - MySQL via DbHelper   │
│  - Sessoes de jogadores │ ──────────────────────────────> │  - Inicializacao tabelas│
│  - IA de mobs           │       (DbHelper bypass)         │  - Operacoes CRUD       │
│  - Combate/buffs        │                                  │                         │
│  - Estado do mundo      │                                  │                         │
└────────┬────────────────┘                                  └─────────────────────────┘
         │
         │ Protocolo binario TCP
         │ (cliente Warspear Online)
         │
┌────────▼────────────────┐
│   Cliente Mobile         │
│   (Warspear Online)      │
└──────────────────────────┘
```

### Fluxo de Dados

1. **Cliente -> GameServer**: Pacotes binarios com opcodes (protocolo nativo do Warspear Online)
2. **GameServer -> DBServer**: Requisicoes JSON via TCP (porta 8050)
3. **GameServer/DBServer -> MySQL**: Conexao direta via MySqlConnector (porta 3306)

---

## 2. Estrutura de Pastas

```
WarspearServer/
├── WarspearServer.sln              # Solucao Visual Studio 2022 (.NET 8.0)
├── schema.sql                      # Schema completo do banco MySQL
├── README.md                       # Este arquivo
│
├── data/
│   ├── server_config.json          # Configuracao do server (portas, taxas, etc)
│   └── server_hello.bin            # Blob binario enviado no handshake (260 bytes)
│
├── Warspear.Common/                # Biblioteca compartilhada
│   ├── Database/
│   │   ├── Account.cs              # Modelo de conta
│   │   ├── Character.cs            # Modelo de personagem
│   │   ├── DbClient.cs             # Cliente TCP para comunicacao com DBSrv
│   │   ├── DbHelper.cs             # Helper MySQL (CRUD completo)
│   │   ├── Guild.cs                # Modelo de guild
│   │   └── ServerConfig.cs         # Configuracao do server
│   ├── Entities/
│   │   ├── Entity.cs               # Classe base (NetId, Nome, Pos, HP)
│   │   ├── Mob.cs                  # Mob com IA (idle/chase/attack/return)
│   │   ├── NPC.cs                  # NPC (dialog/shop/healer)
│   │   └── Player.cs               # Jogador com skills, buffs, inventario
│   ├── Game/
│   │   ├── Buff.cs                 # Sistema de buffs
│   │   ├── DungeonManager.cs       # Gerenciador de dungeons
│   │   ├── ExpSystem.cs            # Sistema de experiencia
│   │   ├── GameWorld.cs            # Mundo do jogo (entidades, mobs, NPCs)
│   │   └── SkillDefs.cs            # Definicoes de skills
│   └── Protocol/
│       ├── Opcodes.cs              # Codigos de operacao (client/server)
│       ├── PacketBuffer.cs         # Buffer de pacotes
│       └── PacketBuilder.cs        # Construtor de pacotes
│
├── Warspear.DBServer/              # Servidor de banco de dados
│   ├── Program.cs                  # Ponto de entrada
│   └── Core/
│       └── DatabaseServer.cs       # TCP server (porta 8050), 14 acoes
│
├── Warspear.GameServer/            # Servidor de jogo
│   ├── Program.cs                  # Ponto de entrada
│   ├── Core/
│   │   ├── GameConnection.cs       # Conexao do cliente + handshake binario
│   │   ├── GameLoop.cs             # (placeholder)
│   │   ├── GameServer.cs           # TCP server (porta 15103) + IA loop
│   │   └── NPCGenerator.cs         # Parser do NPCGener.txt
│   ├── Handlers/
│   │   ├── EntryHandler.cs         # (placeholder)
│   │   ├── MessageHandler.cs       # (placeholder)
│   │   ├── SkillHandler.cs         # (placeholder)
│   │   └── TargetHandler.cs        # (placeholder)
│   └── Data/
│       ├── entry_accepted.bin      # Confirmacao de entrada (6 bytes)
│       ├── entry_area_data.bin     # Dados da area (56 bytes)
│       ├── game_state_template.bin # Estado do jogo (25 KB)
│       ├── NPCGener.txt            # Definicoes de mobs (10 tipos)
│       ├── post_entry_data.bin     # Dados pos-entrada (1.434 bytes)
│       ├── server_hello.bin        # Hello do server (260 bytes)
│       └── world_tutorial.bin      # Dados do mundo/tutorial (2 KB)
│
└── Warspear.ServerGUI/             # Interface grafica (WPF)
    ├── MainWindow.xaml             # Janela principal
    ├── MainWindow.xaml.cs          # Logica da janela
    └── ViewModels/
        └── ServerViewModel.cs      # (placeholder MVVM)
```

---

## 3. Componentes do Sistema

### 3.1 Warspear.Common (Biblioteca Compartilhada)

Projeto class library que contem toda a logica compartilhada entre GameServer e DBServer.

**Dependencia NuGet:**
- `MySqlConnector 2.3.7` - Driver MySQL

### 3.2 Warspear.DBServer (Servidor de Banco de Dados)

- **Tipo**: Console Executable
- **Porta**: 8050 (TCP)
- **Protocolo**: JSON-over-TCP
- **Funcao**: Centraliza todas as operacoes de banco de dados

**14 acoes suportadas:**
| Acao                    | Descricao                          |
|-------------------------|------------------------------------|
| `get_account`           | Busca conta por NetId              |
| `create_account`        | Cria nova conta                    |
| `get_character`         | Busca personagem por ID            |
| `get_character_by_name` | Busca personagem por nome          |
| `get_characters_by_account` | Lista personagens da conta    |
| `create_character`      | Cria novo personagem               |
| `save_character`        | Salva personagem                   |
| `set_online`            | Atualiza status online/offline     |
| `get_guild`             | Busca guild                        |
| `create_guild`          | Cria nova guild                    |
| `get_server_config`     | Busca configuracao do server       |
| `get_exp_brackets`      | Busca faixas de experiencia        |
| `get_mob_templates`     | Busca templates de mobs            |
| `get_dungeons`          | Busca dungeons                     |
| `get_level_xp`          | Busca tabela de XP por nivel       |

### 3.3 Warspear.GameServer (Servidor de Jogo)

- **Tipo**: Console Executable
- **Porta**: 15103 (TCP)
- **Protocolo**: Binario (protocolo nativo Warspear Online)
- **Funcao**: Gerencia conexoes de clientes, combate, IA, mundo

### 3.4 Warspear.ServerGUI (Interface Grafica)

- **Tipo**: WPF Windows Executable
- **Funcao**: Painel de controle para iniciar/parar os servidores
- Inclui console allocado via P/Invoke

---

## 4. Comunicacao entre Servidores

### GameServer -> DBServer (TCP JSON)

O GameServer se conecta ao DBServer via `DbClient` na porta 8050.

**Formato da requisicao:**
```json
{
  "action": "get_character",
  "netid": 12345
}
```

**Formato da resposta:**
```json
{
  "success": true,
  "character": {
    "id": 1,
    "name": "Hero_12345",
    "level": 10,
    "hp": 150
  }
}
```

**Exemplo de uso (C#):**
```csharp
var client = new DbClient();
await client.ConnectAsync("127.0.0.1", 8050);
var character = await client.GetCharacterAsync(12345);
```

### DBServer -> MySQL

O DBServer usa `DbHelper` para conexoes diretas ao MySQL.

---

## 5. Banco de Dados (MySQL)

**Engine**: MySQL / MariaDB  
**Banco**: `ws_genesis`  
**Charset**: utf8mb4

### Tabelas

#### accounts
| Coluna      | Tipo         | Descricao                  |
|-------------|--------------|----------------------------|
| netid       | INT UNSIGNED | PK (ID do cliente)         |
| username    | VARCHAR(64)  | UNICO                      |
| password    | VARCHAR(128) | Senha                      |
| email       | VARCHAR(128) | Email                      |
| created_at  | DATETIME     | Data de criacao            |
| last_login  | DATETIME     | Ultimo login (auto-update) |
| banned      | TINYINT(1)   | 0 = nao banido             |
| ban_reason  | VARCHAR(256) | Motivo do ban              |

#### characters
| Coluna         | Tipo         | Descricao              |
|----------------|--------------|------------------------|
| id             | INT UNSIGNED | PK AUTO_INCREMENT      |
| account_netid  | INT UNSIGNED | FK -> accounts.netid   |
| slot           | TINYINT      | Slot (0-3)             |
| name           | VARCHAR(32)  | UNICO                  |
| char_class     | VARCHAR(32)  | Classe (Warrior, etc)  |
| level          | INT          | Nivel                  |
| xp             | BIGINT       | Experiencia            |
| hp / max_hp    | INT          | Vida atual/maxima      |
| mp / max_mp    | INT          | Mana atual/maximo      |
| attack         | INT          | Ataque                 |
| defense        | INT          | Defesa                 |
| pos_x / pos_y  | INT UNSIGNED | Posicao no mapa        |
| map_id         | INT          | ID do mapa             |
| online         | TINYINT(1)   | 0 = offline            |
| guild_id       | INT UNSIGNED | ID da guild            |
| fame           | INT          | Fama                   |
| gold           | INT          | Gold                   |
| kill_count     | INT          | Kills                  |
| death_count    | INT          | Mortes                 |

#### guilds
| Coluna       | Tipo         | Descricao          |
|--------------|--------------|--------------------|
| id           | INT UNSIGNED | PK AUTO_INCREMENT  |
| name         | VARCHAR(32)  | UNICO              |
| leader_netid | INT UNSIGNED | Lider              |
| level        | INT          | Nivel da guild     |
| fame         | INT          | Fama               |
| gold         | BIGINT       | Gold               |
| max_members  | INT          | Max membros (30)   |

#### guild_members
| PK: (guild_id, netid) | rank TINYINT | joined_at DATETIME |

#### serverconfig
| Coluna          | Tipo         | Descricao                |
|-----------------|--------------|--------------------------|
| id              | INT          | PK, sempre row 1         |
| global_exp_mult | DOUBLE       | Multiplicador global EXP |
| double_xp_rate  | DOUBLE       | Taxa double XP           |
| pvp_enabled     | TINYINT(1)   | PvP ligado               |
| max_level       | INT          | Nivel maximo (120)       |
| event_status    | TINYINT(1)   | Evento ativo             |
| drop_rate       | INT          | Taxa de drop             |
| motd            | VARCHAR(256) | Mensagem do dia          |

#### expbase (Faixas de XP por nivel)
| min_level | max_level | xp_divisor |
7 faixas: Nv1-10 (1.0x) ate Nv101-120 (20.0x)

#### mob_templates
| Coluna       | Tipo         | Descricao        |
|--------------|--------------|------------------|
| id           | INT UNSIGNED | PK               |
| name         | VARCHAR(64)  | Nome do mob      |
| level        | INT          | Nivel            |
| hp           | INT          | Vida             |
| attack       | INT          | Ataque           |
| xp_reward    | INT          | XP recompensa    |
| respawn_time | INT          | Tempo respawn    |
| min/max_x/y  | INT UNSIGNED | Area de spawn    |
| map_id       | INT          | Mapa             |

10 mobs: Rat (Nv1) ate Dragon Wyrmling (Nv50)

#### dungeons
| Coluna       | Tipo         | Descricao         |
|--------------|--------------|-------------------|
| id           | INT UNSIGNED | PK                |
| name         | VARCHAR(64)  | Nome              |
| min/max_level| INT          | Nivel requerido   |
| map_id       | INT          | Mapa              |
| max_players  | INT          | Max jogadores     |

7 dungeons: Goblin Cave (Nv5-20) ate Abyssal Dungeon (Nv90-120)

---

## 6. Arquivos Binarios do Jogo

O server usa blobs binarios capturados do servidor real do Warspear Online. Sao enviados diretamente ao cliente sem parsing.

### Arquivos em `GameServer/Data/`

| Arquivo                  | Tamanho   | Descricao                                    |
|--------------------------|-----------|----------------------------------------------|
| `server_hello.bin`       | 260 B     | Enviado durante handshake de identificacao   |
| `game_state_template.bin`| 25.244 B  | Estado completo do jogo (enviado no login)   |
| `world_tutorial.bin`     | 2.031 B   | Dados do mundo/tutorial                      |
| `entry_area_data.bin`    | 56 B      | Dados da area quando entra no mundo          |
| `entry_accepted.bin`     | 6 B       | Confirmacao de entrada                       |
| `post_entry_data.bin`    | 1.434 B   | Dados pos-entrada                            |
| `NPCGener.txt`           | 1.549 B   | Configuracao dos 10 tipos de mobs            |

### Arquivo em `data/`

| Arquivo            | Tamanho | Descricao                    |
|--------------------|---------|------------------------------|
| `server_hello.bin` | 260 B   | Copia do hello do server     |
| `server_config.json`| 431 B  | Config (portas, taxas, etc)  |

---

## 7. Protocolo de Rede

### Client -> Server (Opcodes)

| Opcode | Hex  | Nome            | Descricao                 |
|--------|------|-----------------|---------------------------|
| 2      | 0x02 | Ping            | Keepalive do cliente      |
| 3      | 0x03 | Status          | Status do cliente         |
| 8      | 0x08 | SkillCast       | Lancar skill              |
| 9      | 0x09 | IdentCreate    | Criar nova conta          |
| 10     | 0x0a | IdentLogin     | Login com conta existente |
| 12     | 0x0c | Action          | Acao/combate              |
| 14     | 0x0e | StateSync       | Sincronizar posicao       |
| 35     | 0x23 | EntityInfo      | Info de entidade          |
| 36     | 0x24 | EntryTail       | Fim da entrada            |
| 38     | 0x26 | MagicRequest    | Pedido de magia           |
| 54     | 0x36 | Entry           | Entrar no mundo           |
| 109    | 0x6d | ClientReady     | Cliente pronto            |
| 152    | 0x98 | TargetSelect    | Selecionar alvo           |
| 155    | 0x9b | EntityRequest   | Pedir info de entidade    |
| 180    | 0xb4 | PlayerState     | Estado do jogador         |
| 244    | 0xf4 | Config          | Configuracao              |
| 248    | 0xf8 | PlayerXml       | Dados XML do jogador      |

### Server -> Client (Opcodes)

| Opcode | Hex  | Nome            | Descricao                 |
|--------|------|-----------------|---------------------------|
| 0      | 0x00 | Keepalive       | Keepalive do server       |
| 4      | 0x04 | Pong            | Resposta ao ping          |
| 5      | 0x05 | ServerUpdate    | Atualizacao do server     |
| 7      | 0x07 | EntityData      | Dados de entidade         |
| 10     | 0x0a | EntityDespawn   | Remover entidade          |
| 13     | 0x0d | EntityId        | ID de entidade            |
| 16     | 0x10 | TimerSync       | Sincronizar timer         |
| 19     | 0x13 | EntityState     | Estado de entidade        |
| 33     | 0x21 | XpUpdate        | Atualizar XP              |
| 55     | 0x37 | HeroConfirm     | Confirmar heroi           |
| 65     | 0x41 | PlayerData      | Dados do jogador          |
| 73     | 0x49 | SkillAck        | Confirmacao de skill (short 6B ou long 15B) |
| 85     | 0x55 | EntityState2    | Estado de entidade (alt)  |
| 122    | 0x7a | LevelUp         | Subir de nivel            |
| 236    | 0xec | WorldData       | Dados do mundo            |
| 244    | 0xf4 | ServerConfig    | Configuracao do server    |

### Formato dos Pacotes

```
[opcode: 1 byte] [tamanho: 1 byte] [payload: N bytes]
```

Pacotes bundle (opcode 0xec) contem multiplos sub-pacotes:
```
[0xec] [tamanho_total] [sub_opcode] [sub_tamanho] [sub_payload] ...
```

### Sub-opcodes do Bundle (0xec)

| Sub-opcode | Nome              | Descricao                         |
|------------|-------------------|-----------------------------------|
| 0x05       | StatChange        | Mudanca de stat (4 bytes)         |
| 0x0a       | BuffData          | Dados de buff                     |
| 0x0c       | SkillEffect       | Efeito visual da skill            |
| 0x0d       | ResourceUpdate    | Mudanca de HP/MP                  |
| 0x0e       | StatValue         | Valor de stat (contem floats)     |
| 0x11       | BuffEntry         | Entrada de buff                   |
| 0x13       | EntityState       | Estado de entidade                |
| 0x14       | EntityData        | Dados de entidade (0x04 = self)   |
| 0x49       | SkillSeqRef       | Referencia a sequencia da skill   |
| 0x55       | StatusFlag        | Flag de status (2 bytes)          |
| 0x56       | Movement          | Atualizacao de posicao            |
| 0x5c       | PlayerPosition    | Posicao do jogador (6 bytes)      |
| 0x8d       | FloatStat         | Stat como float IEEE 754          |
| 0xa7       | BuffApplication   | Aplicacao de buff                 |

---

## 8. Fluxo de Conexao do Cliente

Quando o cliente Warspear Online se conecta:

1. **Client Hello** (80 bytes) - Cliente se identifica
2. **Server** envia 6 bytes de handshake + 260 bytes `server_hello.bin`
3. **Client ACK** (10 bytes) - Cliente confirma
4. **Server** envia 4 bytes ServerAck `[0x7d, 0x02, 0x00, 0x00]`
5. **Client Identity** (15 bytes):
   - Byte 0: `0x09` = criacao de conta, `0x0a` = login existente
   - Bytes 2-5: `uint NetId` (ID unico do jogador)
6. **Server** carrega conta do MySQL, envia `game_state_template.bin` (25 KB)
7. **Server** envia `HeroConfirm` (opcode 0x37) com NetId do jogador
8. **Server** envia `world_tutorial.bin` (2 KB)
9. **Game loop** comeca: server le opcodes binarios do cliente

---

## 9. Sistemas de Jogo

### Combate
- Baseado em skills e buffs com multiplicadores de dano
- Defesa reduz dano: `dano_recebido = dano - (defesa / 2)`
- Ataque base: `10 + nivel * 2`; Defesa base: `5 + nivel`

### IA dos Mobs
- Maquina de estados: **idle -> chase -> attack -> return**
- Raio de aggro e raio de fuga (leash)
- Timer de respawn apos morte

### Sistema de XP (WYD-Style)

**Cálculo de EXP de mobs:**
- `CalculateDiffBonus()`: Multiplicador em 8 níveis baseado na diferença entre nível do mob e do jogador:
  - ≥20 níveis acima: 3.0x (Conqueror)
  - ≥15 níveis acima: 2.5x (vantagem significativa)
  - ≥10 níveis acima: 2.0x (boa vantagem)
  - ≥5 níveis acima: 1.5x (vantagem leve)
  - Mesmo nível: 1.0x
  - ≤5 níveis abaixo: 0.75x
  - ≤10 níveis abaixo: 0.5x (EXP reduzido)
  - ≤15 níveis abaixo: ainda pode ganhar EXP (mínimo 0.25x)
  - ≥16 níveis abaixo: 0x (nenhum EXP)

- `CalculateMobXp(Mob, Player, bool isDungeonKill)`: EXP base do mob × bonus de diferença × multiplicadores
  - Multiplicador global: `GlobalExpMultiplier × DoubleXpRate`
  - Multiplicador de masmorra: 1.5x se `isDungeonKill = true`
  - Divisor por faixa de nível (brackets baseados no nível do jogador)

**CURVA DE PROGRESSÃO (XpToNextLevel):**
- Fórmula WYD: `30 + level × (level + 1) / 2`
- Ex: Nível 1 → 30 EXP, Nível 2 → 33 EXP, Nível 3 → 39 EXP, Nível 10 → 85 EXP
- Escala quadrática: fica mais caro subir de nível aos poucos

**CanGainXp(playerLevel, mobLevel):**
- Permite ganhar EXP enquanto o mob estiver pelo menos 15 níveis abaixo do player
- Abaixo disso, não há ganho de EXP

**Dungeon Bonus:**
- Matanças em masmorras recebem 1.5x mais EXP (`dungeonMult = 1.5`)

### Sistema de Buffs
- Duracao baseada em tempo
- Multiplicador de dano e drenagem de MP
- Remocao automatica ao expirar

### Dungeons
- 7 dungeons definidos com nivel minimo/maximo
- Verificacao de nivel na entrada

### Guilds
- Sistema completo com membros, ranks, gold, fame

---

## 10. Comparacao com WYD/Thyra

| Aspecto               | WYD/Thyra (C++)              | WarspearServer (C# .NET 8)     |
|-----------------------|------------------------------|--------------------------------|
| **Linguagem**         | C++ (Win32 API)              | C# (.NET 8.0)                  |
| **Banco de dados**    | Arquivos binarios (.bin) + MySQL | MySQL (MySqlConnector)      |
| **Conta/Char**        | Arquivos por letra (A-Z/)    | Tabelas MySQL                  |
| **Comunicacao TMSrv<->DBSrv** | Socket binario (porta 7514) | TCP JSON (porta 8050)       |
| **Protocolo client**  | Binario (header 11 bytes)    | Binario (header custom)        |
| **Grid do mundo**     | 4096x4096                    | Em memoria (dicionarios)       |
| **Max usuarios**      | 1000 por server              | 500 (configuravel)             |
| **GUI**               | Win32 HWND                   | WPF (XAML)                     |
| **Porta Game**        | 8281                         | 15103                          |
| **Porta DB**          | 7514                         | 8050                           |

### Arquitetura de Contas/Chars no WYD

```
DBSrv/run/
├── account/          # Arquivos de conta organizados por letra inicial
│   ├── A/            # ex: A/accountname.bin
│   ├── B/
│   └── ...
├── char/             # Arquivos de personagem organizados por letra
│   ├── A/
│   └── ...
└── guild/            # Arquivos de guild
```

No WarspearServer, tudo esta no MySQL (tabelas `accounts`, `characters`, `guilds`).

### Estrutura do WYD Source Server

```
Source Server/Code/
├── Basedef.h         # Definicoes globais, portas, constantes
├── CPSock.h          # Classe de socket (CPSock)
├── TMSrv/            # Game server (157 arquivos .cpp)
│   ├── Server.h      # Declarações globais, grids, arrays
│   ├── ProcessClientMessage.cpp  # Processa pacotes do client
│   ├── ProcessDBMessage.cpp      # Processa pacotes do DBSrv
│   ├── MSG_*.cpp      # Handlers por opcode (60+ handlers)
│   ├── CMob.cpp       # Logica de mobs
│   ├── CUser.cpp      # Gerenciamento de usuarios
│   └── CItem.cpp      # Gerenciamento de itens
└── DBSrv/            # Database server
    ├── Server.h      # Declaracoes globais
    ├── Server.cpp    # Logica principal, socket listen
    ├── CFileDB.h     # Leitura/escrita de arquivos de conta
    ├── dbMySQL.h     # Conexao MySQL
    └── CUser.h       # Gerenciamento de conexoes
```

---

## 11. Configuracao

### data/server_config.json

```json
{
  "server": {
    "name": "Warspear Private Server",
    "game_port": 15103,
    "db_port": 15104,
    "max_connections": 500
  },
  "game": {
    "exp_rate": 1.0,
    "drop_rate": 1.0,
    "mob_respawn_seconds": 30,
    "max_level": 34,
    "safe_zone_x_min": 200,
    "safe_zone_x_max": 400,
    "safe_zone_y_min": 200,
    "safe_zone_y_max": 400
  },
  "database": {
    "type": "json",
    "path": "data/accounts.json"
  }
}
```

### Configuracao MySQL (hardcoded em DbHelper.cs)

```
Host:     192.168.196.168
Port:     3306
User:     richard
Password: CAca@2combat
Database: ws_genesis
```

---

## 12. Compilacao e Execucao

### Requisitos

- .NET 8.0 SDK
- MySQL/MariaDB rodando
- Visual Studio 2022 (opcional)

### Compilar

```bash
dotnet build WarspearServer.sln
```

### Executar DBServer

```bash
dotnet run --project Warspear.DBServer
```

### Executar GameServer

```bash
dotnet run --project Warspear.GameServer
```

### Executar ServerGUI

```bash
dotnet run --project Warspear.ServerGUI
```

O ServerGUI inicia ambos os servidores e aloca um console para logs.

---

## 13. TODO / Melhorias Futuras

### Prioridade Alta

- [ ] **Ler server_config.json** em vez de valores hardcoded
- [ ] **Framing de mensagens TCP** - O DBServer le ate 8192 bytes sem frame boundary. Precisa de protocolo com tamanho prefixado
- [ ] **Deploy level_xp_table.txt** - Copiar o arquivo para o diretorio de build do GameServer (Data/)

### Prioridade Media

- [x] **Sistema de EXP WYD-Style** - Cálculo de EXP baseado em diferença de nível, brackets por faixa e curva WYD (`ExpSystem.cs`)
- [x] **Bônus de Masmorra** - 1.5x EXP em masmorras (`ExpSystem.cs` com `isDungeonKill`)
- [x] **Sistema de Drops Binários** - Drop aleatório de itens (arma/armadura) salvo em arquivos binary em `Data\npc\` (`NPCGenerator.cs`)
- [x] **Geração de Mobs via NPCGener.txt** - Parser e spawn de mobs a partir de arquivo de configuração (`NPCGenerator.cs`)
- [x] **Curva de Nível WYD** - Fórmula `30 + level × (level + 1) / 2` com divisores por faixa (`ExpSystem.cs`)
- [x] **Skills funcionando (buff + combate)** - Bundle com sub(0x14), stat bundle com HP fraction, broadcast de HP update para nearby
- [x] **Fix GUI freeze** - `Task.Run` nos loops do server para nao capturar WPF SynchronizationContext
- [x] **ConfigureAwait(false)** - Evita deadlock em servers dentro do processo WPF
- [x] **Fix timeout MySQL** - CancellationToken ignorado em Windows TCP connect, usando Task.WhenAny com delay 3s
- [x] **Remocao do Kingdom** - Campo removido de todos os modelos (Warspear nao usa)
- [x] **MySQL opcional** - Server inicia sem MySQL, sem CREATE TABLE (tabelas ja existem no banco)

### Prioridade Baixa

- [ ] **Sistema de itens completo** - Inventario, equipamento, drop configurável
- [ ] **Sistema de trade** - Comercio entre jogadores
- [ ] **Sistema de party** - Grupo de jogadores
- [ ] **Sistema de guild completo** - Aliancas, guerras de guild, impostos
- [ ] **Eventos** - Battleground, torre, coliseu (baseado no WYD)
- [ ] **Ranking** - Sistema de ranking de jogadores
- [ ] **Admin tool** - Interface para administracao (ban, teleport, etc)
- [ ] **Logging completo** - SystemLog, ChatLog, ItemLog, HackLog
- [ ] **Anti-cheat** - Verificacao de MAC, IP ban, deteccao de speed hack

---

## Notas Importantes

- Os arquivos `.bin` sao blobs opacos capturados do servidor real. Sao enviados sem parsing
- As skills estao em portugues (Exacerbar, Fortalecer, Precisao, etc)
- O GameServer tem acesso direto ao MySQL para operacoes de conta durante o login, contornando o DBServer
- A IA dos mobs roda a cada 2 segundos no GameServer
- O ServerGUI e uma aplicacao WPF que gerencia ambos os servidores
- MySQL opcional: server inicia sem banco e sem tabelas (tabelas ja existem em `ws_genesis`)

---

## 14. Historico de Sessoes

### Sessao: Port de Python para C# (combate, skills, XP)

**Objetivo:** Portar toda a logica funcional do Python (server_v9.py) para o C# WarspearServer.

**Mudancas realizadas:**

1. **PacketBuilder.cs** - Adicionado `BuildLoot`, `BuildNpcDialog`, `BuildSkillEffect`, `BuildEntityState`
2. **GameConnection.cs - ProcessAction** - Reescrito do zero:
   - Skill multipliers: `{1: 1.0, 2: 1.5, 3: 2.0, 4: 0.5}` hardcoded
   - Target resolution por typeId: 47+ = mobs, ≤15 = NPCs
   - Kill detection com `HandleCombatKill`
   - XP gain com `Player.GainXp()` + `PacketBuilder.BuildLoot`
   - Level up com `Player.LevelUp()` + stat bundle
3. **GameConnection.cs - HandleSkillCast** - Novo handler para opcode 0x08
4. **GameConnection.cs - HandleEntry** - Envia `post_entry_data.bin` + `BuildEntityState`
5. **GameConnection.cs - HandleTargetSelect** - Mapa de typeId para nome
6. **GameWorld.cs** - `FindMobByNetId(uint)`, `FindNearestEnemy(x, y, string name)` overload
7. **Player.cs** - Separado `GainXp()` (retorna bool) de `LevelUp()` para GameServer orquestrar
8. **ExpSystem.cs** - Adicionado `using Warspear.Common.Entities`
9. **ServerConfig.cs** - Adicionado `LevelXpEntry` class
10. **DbHelper.cs** - `LoadLevelXpFromTxt`, `LoadLevelXpFromDbAsync`, `SaveLevelXpToDbAsync`, `GetAccountAsync` com SELECT explicito, `ConnectionTimeout=5`
11. **DatabaseServer.cs** - Handler `get_level_xp`, TCP listen antes do MySQL init
12. **GameServer.cs** - XP table loading (TXT → DB → fallback), DBServer connect com try/catch
13. **DbClient.cs** - `Task.WhenAny` com delay 3s para timeout, Kingdom removido
14. **Character.cs / Account.cs** - Kingdom removido
15. **MainWindow.xaml.cs** - `Dispatcher.Invoke` → `Dispatcher.BeginInvoke` (fix GUI freeze)
16. **GameConnection BroadcastToNearby** - `Write` → `BeginWrite` (non-blocking)
17. **GameServer StartAsync** - `Task.Run(AcceptLoop)` + `Task.Run(AiTickLoop)` para evitar SynchronizationContext do WPF
18. **GameConnection SendAsync** - `ConfigureAwait(false)` para evitar deadlock no WPF

**Fix de skills visuais (baseado em capturas reais):**

O analise de capturas (`captures/skills-ligerinhu.pcapng`) revelou que o server real envia:
- Sub(0x14, [0x04]) no bundle principal de skill - **faltava no C#**
- Sub(0x8d, [0x01, float(hpFraction)]) no stat bundle - **faltava no C#**
- Broadcast de HP update para nearby players - **faltava no C#**
- Seq byte (0xd3, 0xd4...) no 0x49 sub e no 0x13 sub - implementado

**Fix de GUI freeze:**

Quando ambos servers rodam dentro do processo WPF (GUI), as tasks herdavam o SynchronizationContext. Todo `await` tentava voltar para a UI thread, causando deadlock.

Solucao: `Task.Run(AcceptLoop)` e `Task.Run(AiTickLoop)` forcam execucao no thread pool. `ConfigureAwait(false)` em `SendAsync` evita captura de contexto.

**Conexoes de rede:**

| Componente | Endpoint | Descricao |
|-----------|----------|-----------|
| GameServer | 0.0.0.0:15103 | Aceita conexoes de clientes |
| DBServer | 0.0.0.0:8050 | Aceita conexoes do GameServer |
| MySQL | 192.168.196.168:3306 | Banco ws_genesis (user: richard) |
| GameServer→DBServer | 127.0.0.1:8050 | Conexao local (3s timeout) |

**Arquivos de captura de referencia:**
- `warspear-bot/server/captures/skills-ligerinhu.pcapng` - Captura de skill ativa (Exacerbação)
- `warspear-bot/server/captures/skill_response_summary.txt` - Analise detalhada dos pacotes

### Sessao: Fix de estabilidade do server

**Problemas resolvidos:**
1. GUI freeze ao ativar skill - causado por SynchronizationContext do WPF
2. Timeout na conexao MySQL - Windows ignora CancellationToken em TCP connect
3. DBServer crashava se MySQL indisponivel - agora inicia com try/catch
4. `GetAccountAsync` usava SELECT * - agora usa colunas explicitas
