-- One row per test run, pass or fail. (station_id, slot, tested_at) is the natural key: a station
-- that resends a result after a timeout hits the unique key and INSERT IGNORE drops the copy.
CREATE TABLE test_results (
    id                   BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    station_id           VARCHAR(32)      NOT NULL,
    slot                 TINYINT UNSIGNED NOT NULL,
    stage                VARCHAR(8)       NOT NULL,
    serial_number        VARCHAR(32)      NOT NULL,
    work_order           VARCHAR(32)      NOT NULL,
    product_code         VARCHAR(32)      NOT NULL,
    operator             VARCHAR(32)      NOT NULL,
    firmware_version     VARCHAR(16)      NOT NULL,
    passed               BOOLEAN          NOT NULL,
    failure_code         VARCHAR(8)       NOT NULL DEFAULT '',
    cycle_time_ms        INT              NOT NULL,
    tested_at            DATETIME(3)      NOT NULL,
    center_frequency_mhz DOUBLE           NULL,
    insertion_loss_db    DOUBLE           NULL,
    bandwidth_mhz        DOUBLE           NULL,
    UNIQUE KEY uq_run (station_id, slot, tested_at),
    KEY ix_serial (serial_number),
    KEY ix_stage_day (stage, tested_at),
    KEY ix_failure (failure_code)
);

-- Lookup table: each failure code's text is stored once.
CREATE TABLE fault_description (
    failure_code VARCHAR(8)   PRIMARY KEY,
    description  VARCHAR(120) NOT NULL
);

-- Last serial number issued per product. Only ever changed by one atomic UPDATE.
CREATE TABLE serial_counter (
    product_code VARCHAR(32) PRIMARY KEY,
    last_number  BIGINT UNSIGNED NOT NULL
);
