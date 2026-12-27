-- Removes the data of modules that WhitehatOne no longer has: leave, payroll, performance, tasks,
-- recruitment, HR requests and the old organisation lists (branches, designations, teams, grades).
-- Leave, payroll and performance are planned to return: do not run this if their old data is still wanted.
--
-- THIS PERMANENTLY DELETES DATA. Before running it:
--   1. Back up the database.
--   2. Publish the new version of both the website and the API. The previous version needs these tables.
-- Run it once in the application's database. Running it again does no harm.
--
-- Kept: employees, attendance, offices, shifts, roles, documents, all audit history, companies,
-- departments and company policies.

-- Stops here with an error when the wrong database is selected.
SELECT COUNT(*) AS access_records_before FROM hr_access_records;

-- ===== Tables, dependent ones first =====
DROP TABLE IF EXISTS hr_leave_approvals;
DROP TABLE IF EXISTS hr_leave_applications;
DROP TABLE IF EXISTS hr_leave_ledger;
DROP TABLE IF EXISTS hr_leave_entitlements;
DROP TABLE IF EXISTS hr_leave_policies;
DROP TABLE IF EXISTS hr_leave_types;
DROP TABLE IF EXISTS hr_holidays;

DROP TABLE IF EXISTS hr_payroll_run_lines;
DROP TABLE IF EXISTS hr_payroll_runs;
DROP TABLE IF EXISTS hr_payroll_periods;
DROP TABLE IF EXISTS hr_employee_salaries;
DROP TABLE IF EXISTS hr_payroll_structure_lines;
DROP TABLE IF EXISTS hr_payroll_structures;
DROP TABLE IF EXISTS hr_payroll_components;
DROP TABLE IF EXISTS hr_payroll_audit;
DROP TABLE IF EXISTS hr_statutory_rules;

DROP TABLE IF EXISTS hr_performance_records;
DROP TABLE IF EXISTS hr_performance_assignments;
DROP TABLE IF EXISTS hr_performance_kpis;
DROP TABLE IF EXISTS hr_kra_categories;
DROP TABLE IF EXISTS hr_performance_cycles;
DROP TABLE IF EXISTS hr_performance_pips;

DROP TABLE IF EXISTS hr_work_approvals;
DROP TABLE IF EXISTS hr_work_task_attachments;
DROP TABLE IF EXISTS hr_work_task_comments;
DROP TABLE IF EXISTS hr_work_task_history;
DROP TABLE IF EXISTS hr_work_tasks;
DROP TABLE IF EXISTS hr_work_task_categories;
DROP TABLE IF EXISTS hr_work_project_members;
DROP TABLE IF EXISTS hr_work_projects;

DROP TABLE IF EXISTS hr_candidate_applications;
DROP TABLE IF EXISTS hr_candidates;
DROP TABLE IF EXISTS hr_recruitment_openings;
DROP TABLE IF EXISTS hr_onboarding_checklists;
DROP TABLE IF EXISTS hr_request_comments;
DROP TABLE IF EXISTS hr_requests;
DROP TABLE IF EXISTS hr_notifications;
DROP TABLE IF EXISTS hr_organization_catalog;

-- ===== Columns used only by those modules =====
DROP PROCEDURE IF EXISTS hr_cleanup_column;
DELIMITER //
CREATE PROCEDURE hr_cleanup_column(IN table_key VARCHAR(64), IN column_key VARCHAR(64))
BEGIN
    DECLARE link VARCHAR(64);
    remove_links: LOOP
        SET link=(SELECT MIN(k.CONSTRAINT_NAME) FROM information_schema.KEY_COLUMN_USAGE k
            WHERE k.TABLE_SCHEMA=DATABASE() AND k.TABLE_NAME=table_key AND k.COLUMN_NAME=column_key AND k.REFERENCED_TABLE_NAME IS NOT NULL);
        IF link IS NULL THEN LEAVE remove_links; END IF;
        SET @cleanup=CONCAT('ALTER TABLE `',table_key,'` DROP FOREIGN KEY `',link,'`');
        PREPARE cleanup_step FROM @cleanup;
        EXECUTE cleanup_step;
        DEALLOCATE PREPARE cleanup_step;
    END LOOP;
    IF EXISTS(SELECT 1 FROM information_schema.COLUMNS c WHERE c.TABLE_SCHEMA=DATABASE() AND c.TABLE_NAME=table_key AND c.COLUMN_NAME=column_key) THEN
        SET @cleanup=CONCAT('ALTER TABLE `',table_key,'` DROP COLUMN `',column_key,'`');
        PREPARE cleanup_step FROM @cleanup;
        EXECUTE cleanup_step;
        DEALLOCATE PREPARE cleanup_step;
    END IF;
END//
DELIMITER ;
CALL hr_cleanup_column('hr_employee_companies','TeamId');
CALL hr_cleanup_column('hr_employee_companies','GradeId');
CALL hr_cleanup_column('hr_access_records','BranchId');
CALL hr_cleanup_column('hr_access_records','Amount');
DROP PROCEDURE hr_cleanup_column;

-- ===== Saved records, module entries and permissions of those modules =====
DROP TEMPORARY TABLE IF EXISTS cleanup_modules;
CREATE TEMPORARY TABLE cleanup_modules (Code VARCHAR(64) PRIMARY KEY);
INSERT INTO cleanup_modules (Code) VALUES
('leave'),('leave-records'),('payroll'),('salary-records'),('performance'),('performance-records'),('tasks'),('recruitment'),
('hr-requests'),('organisation'),('branches'),('locations'),('designations'),('teams'),('employment-types'),('grades');

DROP TEMPORARY TABLE IF EXISTS cleanup_records;
CREATE TEMPORARY TABLE cleanup_records (Id INT PRIMARY KEY);
INSERT IGNORE INTO cleanup_records (Id) SELECT r.Id FROM hr_access_records r JOIN cleanup_modules m
    ON m.Code=CASE WHEN r.Page='modules' THEN r.Code WHEN r.Page IN ('permissions','authorities') THEN r.Module ELSE r.Page END
    WHERE r.Page<>'companies';
INSERT IGNORE INTO cleanup_records (Id) SELECT g.Id FROM hr_access_records g JOIN hr_access_records p ON p.Id=g.PermissionId
    JOIN cleanup_modules m ON m.Code=p.Module WHERE g.Page='role-permissions' AND p.Page='permissions';

START TRANSACTION;
UPDATE hr_access_records r JOIN cleanup_records c ON c.Id=r.Id
SET r.Archived=TRUE, r.OfficeId=IF(r.Page='locations',NULL,r.OfficeId);
-- Audit history cannot be deleted, so records it refers to stay archived. All others are deleted, assignments first.
DELETE r FROM hr_access_records r JOIN cleanup_records c ON c.Id=r.Id
    LEFT JOIN hr_access_audit a ON a.RecordId=r.Id WHERE a.Id IS NULL AND r.Page<>'permissions';
DELETE r FROM hr_access_records r JOIN cleanup_records c ON c.Id=r.Id LEFT JOIN hr_access_audit a ON a.RecordId=r.Id
    LEFT JOIN hr_access_records used ON used.PermissionId=r.Id WHERE a.Id IS NULL AND used.Id IS NULL AND r.Page='permissions';
COMMIT;

SELECT COUNT(*) AS archived_because_of_audit_history FROM hr_access_records r JOIN cleanup_records c ON c.Id=r.Id;
DROP TEMPORARY TABLE cleanup_records;
DROP TEMPORARY TABLE cleanup_modules;
SELECT 'Cleanup finished' AS result;
