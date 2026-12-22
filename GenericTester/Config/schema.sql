-- How this station is set up. Test results never go here; they belong to the MES.
-- Runs at every start: creates what is missing and leaves what is there alone.

CREATE TABLE IF NOT EXISTS station (
    id          TEXT PRIMARY KEY,
    line        TEXT NOT NULL,
    description TEXT NOT NULL
);

-- What can be built, and the filter each product must have.
CREATE TABLE IF NOT EXISTS product (
    name                TEXT PRIMARY KEY,
    code                TEXT NOT NULL UNIQUE,
    description         TEXT NOT NULL,
    center_mhz          REAL NOT NULL,
    center_tolerance    REAL NOT NULL CHECK (center_tolerance > 0),
    min_bandwidth_mhz   REAL NOT NULL CHECK (min_bandwidth_mhz > 0),
    max_loss_db         REAL NOT NULL
);

-- Limits every unit must meet, whatever the product. The CHECK on id keeps this to one row.
CREATE TABLE IF NOT EXISTS unit_limits (
    id                INTEGER PRIMARY KEY CHECK (id = 1),
    released_firmware TEXT    NOT NULL,
    flash_timeout_ms  INTEGER NOT NULL,
    boot_wait_ms      INTEGER NOT NULL,
    min_current_ma    REAL    NOT NULL,
    max_current_ma    REAL    NOT NULL,
    min_temperature_c REAL    NOT NULL,
    max_temperature_c REAL    NOT NULL
);

-- One row per nest, with its label printer. printer '' = labels are only saved as files.
CREATE TABLE IF NOT EXISTS slot (
    number      INTEGER PRIMARY KEY,
    enabled     INTEGER NOT NULL DEFAULT 1,
    printer     TEXT    NOT NULL DEFAULT '',
    offset_x_mm REAL    NOT NULL DEFAULT 0,
    offset_y_mm REAL    NOT NULL DEFAULT 0
);

-- Only instruments that are not simulated have a row. address = COM port, or host:port.
CREATE TABLE IF NOT EXISTS slot_instrument (
    slot    INTEGER NOT NULL REFERENCES slot (number),
    device  TEXT    NOT NULL,
    driver  TEXT    NOT NULL,
    address TEXT    NOT NULL,
    PRIMARY KEY (slot, device)
);

INSERT INTO station SELECT 'GT-STATION-01', 'Line 1', 'RF front-end module test' WHERE NOT EXISTS (SELECT 1 FROM station);

INSERT OR IGNORE INTO product VALUES
    ('FEM-5G2', 'GT-FEM-5250', '5.25 GHz front-end module', 5250, 15, 160, 2.0),
    ('FEM-6G5', 'GT-FEM-6500', '6.5 GHz front-end module',  6500, 20, 200, 2.2);

INSERT OR IGNORE INTO unit_limits VALUES (1, '1.4.2', 10000, 300, 80, 200, 10, 45);
