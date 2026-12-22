-- Views for dashboards and BI tools (import these, not the raw table).

CREATE OR REPLACE VIEW v_station_yield AS
SELECT station_id,
       stage,
       DATE(tested_at)                              AS day,
       COUNT(*)                                     AS tested,
       SUM(passed)                                  AS passed,
       ROUND(100 * SUM(passed) / COUNT(*), 1)       AS yield_pct,
       ROUND(AVG(cycle_time_ms) / 1000, 1)          AS avg_cycle_s
FROM test_results
GROUP BY station_id, stage, DATE(tested_at);

CREATE OR REPLACE VIEW v_defect_pareto AS
SELECT r.stage,
       r.failure_code,
       COALESCE(f.description, '(no description)')  AS description,
       COUNT(*)                                     AS fails
FROM test_results r
LEFT JOIN fault_description f ON f.failure_code = r.failure_code
WHERE r.passed = 0
GROUP BY r.stage, r.failure_code, f.description;

-- First-pass yield: only each unit's first run at a stage counts, so retests can't hide a problem.
CREATE OR REPLACE VIEW v_first_pass_yield AS
SELECT r.stage,
       COUNT(*)                                     AS units,
       SUM(r.passed)                                AS passed_first_time,
       ROUND(100 * SUM(r.passed) / COUNT(*), 1)     AS first_pass_yield_pct
FROM test_results r
JOIN (SELECT stage, serial_number, MIN(tested_at) AS first_at
      FROM test_results
      WHERE serial_number <> ''
      GROUP BY stage, serial_number) firsts
  ON firsts.stage = r.stage AND firsts.serial_number = r.serial_number AND firsts.first_at = r.tested_at
GROUP BY r.stage;
