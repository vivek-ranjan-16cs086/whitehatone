-- Apply after 001_access_management.sql in the same database.
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_access_records' AND COLUMN_NAME='Amount'),'SELECT 1','ALTER TABLE hr_access_records ADD COLUMN Amount DECIMAL(16,2) NULL');
PREPARE org_upgrade FROM @ddl;
EXECUTE org_upgrade;
DEALLOCATE PREPARE org_upgrade;
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_employee_companies' AND COLUMN_NAME='TeamId'),'SELECT 1','ALTER TABLE hr_employee_companies ADD COLUMN TeamId INT NULL, ADD FOREIGN KEY (TeamId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT');
PREPARE org_upgrade FROM @ddl;
EXECUTE org_upgrade;
DEALLOCATE PREPARE org_upgrade;
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_employee_companies' AND COLUMN_NAME='GradeId'),'SELECT 1','ALTER TABLE hr_employee_companies ADD COLUMN GradeId INT NULL, ADD FOREIGN KEY (GradeId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT');
PREPARE org_upgrade FROM @ddl;
EXECUTE org_upgrade;
DEALLOCATE PREPARE org_upgrade;
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_access_records' AND COLUMN_NAME='OfficeId'),'SELECT 1','ALTER TABLE hr_access_records ADD COLUMN OfficeId INT NULL, ADD FOREIGN KEY (OfficeId) REFERENCES hr_offices(Id) ON DELETE RESTRICT');
PREPARE org_upgrade FROM @ddl;
EXECUTE org_upgrade;
DEALLOCATE PREPARE org_upgrade;
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_access_records' AND COLUMN_NAME='BranchId'),'SELECT 1','ALTER TABLE hr_access_records ADD COLUMN BranchId INT NULL, ADD FOREIGN KEY (BranchId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT');
PREPARE org_upgrade FROM @ddl;
EXECUTE org_upgrade;
DEALLOCATE PREPARE org_upgrade;
CREATE TABLE IF NOT EXISTS hr_staff_documents (
 RecordId INT PRIMARY KEY, Content LONGBLOB NOT NULL, FOREIGN KEY(RecordId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_employment_events (
 Id BIGINT AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, Actor VARCHAR(255) NOT NULL,
 At DATETIME(6) NOT NULL, Operation VARCHAR(64) NOT NULL, BeforeJson LONGTEXT, AfterJson LONGTEXT NOT NULL,
 INDEX ix_employment_events(EmployeeId,Id), FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
INSERT INTO hr_access_records (Company,Page,Name,Code,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt,Revision)
SELECT DISTINCT org.company_name,'companies',org.company_name,IF(BINARY org.company_name=BINARY 'WhitehatOne','WHO',LEFT(SHA2(org.company_name,256),10)),'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6),1
FROM (SELECT 'WhitehatOne' AS company_name UNION SELECT Company FROM hr_employee_companies) org WHERE CHAR_LENGTH(org.company_name)>0 AND NOT EXISTS (SELECT 1 FROM hr_access_records r WHERE r.Page='companies' AND r.Company=org.company_name);
INSERT INTO hr_access_records (Company,Page,Name,Code,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt,Revision,OfficeId)
SELECT DISTINCT 'WhitehatOne','locations',o.Name,CONCAT('OFF-',o.Id),'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6),1,o.Id
FROM hr_offices o WHERE o.Name<>'' AND NOT EXISTS (SELECT 1 FROM hr_access_records r WHERE r.Page='locations' AND r.OfficeId=o.Id);
INSERT INTO hr_access_records (Company,Page,Name,Code,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt,Revision)
SELECT DISTINCT COALESCE(c.Company,'WhitehatOne'),'departments',e.Department,LEFT(SHA2(e.Department,256),20),'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6),1
FROM hr_employees e LEFT JOIN hr_employee_companies c ON c.EmployeeId=e.Id WHERE e.Department<>'' AND NOT EXISTS (SELECT 1 FROM hr_access_records r WHERE r.Page='departments' AND r.Company=COALESCE(c.Company,'WhitehatOne') AND r.Name=e.Department);
INSERT INTO hr_access_records (Company,Page,Name,Code,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt,Revision)
SELECT DISTINCT COALESCE(c.Company,'WhitehatOne'),'designations',e.Designation,LEFT(SHA2(e.Designation,256),20),'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6),1
FROM hr_employees e LEFT JOIN hr_employee_companies c ON c.EmployeeId=e.Id WHERE e.Designation<>'' AND NOT EXISTS (SELECT 1 FROM hr_access_records r WHERE r.Page='designations' AND r.Company=COALESCE(c.Company,'WhitehatOne') AND r.Name=e.Designation);
INSERT INTO hr_access_records (Company,Page,Name,Code,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt,Revision)
SELECT DISTINCT COALESCE(c.Company,'WhitehatOne'),'employment-types',d.EmploymentType,LEFT(SHA2(d.EmploymentType,256),20),'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6),1
FROM hr_employees e LEFT JOIN hr_employee_companies c ON c.EmployeeId=e.Id JOIN hr_employee_details d ON d.EmployeeId=e.Id WHERE d.EmploymentType<>'' AND NOT EXISTS (SELECT 1 FROM hr_access_records r WHERE r.Page='employment-types' AND r.Company=COALESCE(c.Company,'WhitehatOne') AND r.Name=d.EmploymentType);
-- Preserve historical changes made through existing staff and attendance entry points.
INSERT INTO hr_employee_details(EmployeeId)
SELECT e.Id FROM hr_employees e LEFT JOIN hr_employee_details d ON d.EmployeeId=e.Id WHERE d.EmployeeId IS NULL;
DROP PROCEDURE IF EXISTS hr_backfill_employee_codes;
DELIMITER //
CREATE PROCEDURE hr_backfill_employee_codes()
BEGIN
    DECLARE done BOOLEAN DEFAULT FALSE;
    DECLARE employee_id INT;
    DECLARE basis VARCHAR(32);
    DECLARE candidate VARCHAR(40);
    DECLARE suffix INT;
    DECLARE missing CURSOR FOR
        SELECT d.EmployeeId, CONCAT(c.Code,'-',LPAD(d.EmployeeId,GREATEST(6,CHAR_LENGTH(d.EmployeeId)),'0'))
        FROM hr_employee_details d LEFT JOIN hr_employee_companies m ON m.EmployeeId=d.EmployeeId
        JOIN hr_access_records c ON c.Page='companies' AND c.Company=COALESCE(m.Company,'WhitehatOne')
        WHERE d.Code IS NULL OR d.Code='';
    DECLARE CONTINUE HANDLER FOR NOT FOUND SET done=TRUE;
    OPEN missing;
    fill_codes: LOOP
        FETCH missing INTO employee_id,basis;
        IF done THEN LEAVE fill_codes; END IF;
        SET candidate=basis,suffix=0;
        WHILE EXISTS(SELECT 1 FROM hr_employee_details WHERE Code=candidate) DO
            SET suffix=suffix+1,candidate=CONCAT(basis,'-',suffix);
        END WHILE;
        UPDATE hr_employee_details SET Code=candidate WHERE EmployeeId=employee_id;
    END LOOP;
    CLOSE missing;
END//
DELIMITER ;
CALL hr_backfill_employee_codes();
DROP PROCEDURE hr_backfill_employee_codes;
DROP TRIGGER IF EXISTS hr_employee_job_history;
CREATE TRIGGER hr_employee_job_history AFTER UPDATE ON hr_employees FOR EACH ROW
 INSERT INTO hr_employment_events(EmployeeId,Actor,At,Operation,BeforeJson,AfterJson)
 SELECT NEW.Id,CURRENT_USER(),UTC_TIMESTAMP(6),'employment-change',
 JSON_OBJECT('Department',OLD.Department,'Designation',OLD.Designation,'OfficeId',OLD.OfficeId,'ShiftId',OLD.ShiftId),
 JSON_OBJECT('Department',NEW.Department,'Designation',NEW.Designation,'OfficeId',NEW.OfficeId,'ShiftId',NEW.ShiftId)
 WHERE OLD.Department<>NEW.Department OR OLD.Designation<>NEW.Designation OR OLD.OfficeId<>NEW.OfficeId OR OLD.ShiftId<>NEW.ShiftId;

