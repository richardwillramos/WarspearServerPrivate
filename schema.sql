-- Warspear Online - Database Schema
-- MySQL / MariaDB

CREATE DATABASE IF NOT EXISTS warspear CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE warspear;

-- ============================================
-- ACCOUNTS
-- ============================================
CREATE TABLE IF NOT EXISTS accounts (
    netid       INT UNSIGNED    NOT NULL PRIMARY KEY,
    username    VARCHAR(64)     NOT NULL,
    password    VARCHAR(128)    NOT NULL DEFAULT '',
    email       VARCHAR(128)    NOT NULL DEFAULT '',
    created_at  DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login  DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    banned      TINYINT(1)      NOT NULL DEFAULT 0,
    ban_reason  VARCHAR(256)    NOT NULL DEFAULT '',
    UNIQUE KEY idx_username (username)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- ============================================
-- CHARACTERS
-- ============================================
CREATE TABLE IF NOT EXISTS characters (
    id              INT UNSIGNED    NOT NULL AUTO_INCREMENT PRIMARY KEY,
    account_netid   INT UNSIGNED    NOT NULL,
    slot            TINYINT UNSIGNED NOT NULL DEFAULT 0,
    name            VARCHAR(32)     NOT NULL,
    char_class      VARCHAR(32)     NOT NULL DEFAULT 'Warrior',
    kingdom         VARCHAR(32)     NOT NULL DEFAULT 'Sentinel',
    level           INT             NOT NULL DEFAULT 1,
    xp              BIGINT          NOT NULL DEFAULT 0,
    hp              INT             NOT NULL DEFAULT 100,
    max_hp          INT             NOT NULL DEFAULT 100,
    mp              INT             NOT NULL DEFAULT 50,
    max_mp          INT             NOT NULL DEFAULT 50,
    attack          INT             NOT NULL DEFAULT 10,
    defense         INT             NOT NULL DEFAULT 5,
    pos_x           INT UNSIGNED    NOT NULL DEFAULT 300,
    pos_y           INT UNSIGNED    NOT NULL DEFAULT 300,
    map_id          INT             NOT NULL DEFAULT 0,
    online          TINYINT(1)      NOT NULL DEFAULT 0,
    guild_id        INT UNSIGNED    NULL DEFAULT NULL,
    fame            INT             NOT NULL DEFAULT 0,
    gold            INT             NOT NULL DEFAULT 0,
    kill_count      INT             NOT NULL DEFAULT 0,
    death_count     INT             NOT NULL DEFAULT 0,
    created_at      DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_login      DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY idx_name (name),
    INDEX idx_account (account_netid),
    INDEX idx_guild (guild_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- ============================================
-- GUILDS
-- ============================================
CREATE TABLE IF NOT EXISTS guilds (
    id              INT UNSIGNED    NOT NULL AUTO_INCREMENT PRIMARY KEY,
    name            VARCHAR(32)     NOT NULL,
    leader_netid    INT UNSIGNED    NOT NULL,
    level           INT             NOT NULL DEFAULT 1,
    fame            INT             NOT NULL DEFAULT 0,
    gold            BIGINT          NOT NULL DEFAULT 0,
    max_members     INT             NOT NULL DEFAULT 30,
    created_at      DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY idx_guild_name (name)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- ============================================
-- GUILD MEMBERS
-- ============================================
CREATE TABLE IF NOT EXISTS guild_members (
    guild_id        INT UNSIGNED    NOT NULL,
    netid           INT UNSIGNED    NOT NULL,
    rank            TINYINT         NOT NULL DEFAULT 0,
    joined_at       DATETIME        NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (guild_id, netid),
    INDEX idx_member (netid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- ============================================
-- SERVER CONFIG
-- ============================================
CREATE TABLE IF NOT EXISTS serverconfig (
    id                  INT         NOT NULL DEFAULT 1 PRIMARY KEY,
    global_exp_mult     DOUBLE      NOT NULL DEFAULT 1.0,
    double_xp_rate      DOUBLE      NOT NULL DEFAULT 1.0,
    pvp_enabled         TINYINT(1)  NOT NULL DEFAULT 1,
    max_level           INT         NOT NULL DEFAULT 120,
    event_status        TINYINT(1)  NOT NULL DEFAULT 0,
    drop_rate           INT         NOT NULL DEFAULT 1,
    motd                VARCHAR(256) NOT NULL DEFAULT 'Welcome to Warspear Online!'
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

INSERT IGNORE INTO serverconfig (id) VALUES (1);

-- ============================================
-- EXP BRACKETS (divisor por faixa de nivel)
-- ============================================
CREATE TABLE IF NOT EXISTS expbase (
    id          INT         NOT NULL AUTO_INCREMENT PRIMARY KEY,
    min_level   INT         NOT NULL,
    max_level   INT         NOT NULL,
    xp_divisor  DOUBLE      NOT NULL DEFAULT 1.0,
    INDEX idx_level_range (min_level, max_level)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Brackets padrao (ajuste conforme necessario)
INSERT IGNORE INTO expbase (id, min_level, max_level, xp_divisor) VALUES
(1,   1,   10,   1.0),
(2,  11,   25,   1.5),
(3,  26,   40,   2.5),
(4,  41,   60,   4.0),
(5,  61,   80,   7.0),
(6,  81,  100,  12.0),
(7, 101,  120,  20.0);

-- ============================================
-- MOB TEMPLATES
-- ============================================
CREATE TABLE IF NOT EXISTS mob_templates (
    id              INT UNSIGNED    NOT NULL AUTO_INCREMENT PRIMARY KEY,
    name            VARCHAR(64)     NOT NULL,
    level           INT             NOT NULL DEFAULT 1,
    hp              INT             NOT NULL DEFAULT 50,
    attack          INT             NOT NULL DEFAULT 8,
    xp_reward       INT             NOT NULL DEFAULT 20,
    respawn_time    INT             NOT NULL DEFAULT 30,
    min_x           INT UNSIGNED    NOT NULL DEFAULT 0,
    max_x           INT UNSIGNED    NOT NULL DEFAULT 0,
    min_y           INT UNSIGNED    NOT NULL DEFAULT 0,
    max_y           INT UNSIGNED    NOT NULL DEFAULT 0,
    map_id          INT             NOT NULL DEFAULT 0
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Mobs de exemplo (tutorial area)
INSERT IGNORE INTO mob_templates (id, name, level, hp, attack, xp_reward, respawn_time, min_x, max_x, min_y, max_y, map_id) VALUES
(1,  'Rat',           1,   30,    3,    8,   20,  200, 400,  200, 400,  0),
(2,  'Wild Wolf',     3,   60,    7,   18,   25,  200, 400,  200, 400,  0),
(3,  'Skeleton',      5,  100,   12,   30,   30,  250, 450,  250, 450,  0),
(4,  'Goblin Scout',  8,  160,   18,   50,   35,  300, 500,  300, 500,  0),
(5,  'Dark Sprite',  12,  250,   25,   80,   40,  400, 600,  400, 600,  0),
(6,  'Forest Bear',  15,  400,   32,  120,   45,  500, 700,  500, 700,  0),
(7,  'Orc Warrior',  20,  600,   45,  200,   50,  600, 800,  600, 800,  0),
(8,  'Troll Shaman',  25,  900,   55,  320,   55,  700, 900,  700, 900,  0),
(9,  'Stone Golem',  35, 1500,   80,  600,   60,  800, 1000, 800, 1000, 0),
(10, 'Dragon Wyrmling',50, 3000, 120, 1500,   90,  900, 1100, 900, 1100, 0);

-- ============================================
-- DUNGEONS
-- ============================================
CREATE TABLE IF NOT EXISTS dungeons (
    id              INT UNSIGNED    NOT NULL AUTO_INCREMENT PRIMARY KEY,
    name            VARCHAR(64)     NOT NULL,
    min_level       INT             NOT NULL DEFAULT 1,
    max_level       INT             NOT NULL DEFAULT 999,
    map_id          INT             NOT NULL,
    max_players     INT             NOT NULL DEFAULT 5,
    respawn_time    INT             NOT NULL DEFAULT 60
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

INSERT IGNORE INTO dungeons (id, name, min_level, max_level, map_id, max_players) VALUES
(1, 'Goblin Cave',       5,   20,   1,  4),
(2, 'Undead Crypt',     15,   35,   2,  5),
(3, 'Spider Nest',      25,   45,   3,  5),
(4, 'Orc Fortress',     35,   55,   4,  5),
(5, 'Shadow Realm',     50,   70,   5,  5),
(6, 'Dragon Lair',      70,   90,   6,  5),
(7, 'Abyssal Dungeon',  90,  120,   7,  5);
