-- Combined WhitehatOne database setup: apply in the application's Identity database.
-- Source scripts are concatenated in dependency order.

-- ===== attendance.sql =====
-- Run in the application's Identity database for initial setup or upgrade.
CREATE TABLE IF NOT EXISTS `hr_job_roles` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` varchar(100) NOT NULL,
    UNIQUE KEY `IX_hr_job_roles_Name` (`Name`),
    PRIMARY KEY (`Id`)
);
CREATE TABLE IF NOT EXISTS `hr_organization_catalog` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Kind` varchar(40) NOT NULL,
    `Name` varchar(150) NOT NULL,
    `Code` varchar(50) NULL,
    `Description` varchar(1000) NULL,
    `Active` tinyint(1) NOT NULL DEFAULT 1,
    `CreatedUtc` datetime(6) NOT NULL,
    `UpdatedUtc` datetime(6) NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `IX_org_catalog_kind_code` (`Kind`, `Code`),
    KEY `IX_org_catalog_kind_name` (`Kind`, `Name`)
);
CREATE TABLE IF NOT EXISTS `hr_offices` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Latitude` double NOT NULL,
    `Longitude` double NOT NULL,
    `RadiusMeters` int NOT NULL,
    PRIMARY KEY (`Id`)
);
CREATE TABLE IF NOT EXISTS `hr_shifts` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Start` time NOT NULL,
    `GraceMinutes` int NOT NULL,
    `HalfDayMinutes` int NOT NULL,
    `FullDayMinutes` int NOT NULL,
    `MultiplePunches` tinyint(1) NOT NULL,
    PRIMARY KEY (`Id`)
);
CREATE TABLE IF NOT EXISTS `hr_employees` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Email` longtext NOT NULL,
    `Name` longtext NOT NULL,
    `Department` longtext NOT NULL,
    `Designation` longtext NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    `UserId` varchar(255) NOT NULL,
    `JobRoleId` int NULL,
    `Revision` int NOT NULL,
    PRIMARY KEY (`Id`),
    UNIQUE KEY `IX_hr_employees_UserId` (`UserId`),
    KEY `IX_hr_employees_JobRoleId` (`JobRoleId`),
    KEY `IX_hr_employees_OfficeId` (`OfficeId`),
    KEY `IX_hr_employees_ShiftId` (`ShiftId`),
    CONSTRAINT `FK_hr_employees_hr_job_roles_JobRoleId` FOREIGN KEY (`JobRoleId`) REFERENCES `hr_job_roles` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_hr_employees_hr_offices_OfficeId` FOREIGN KEY (`OfficeId`) REFERENCES `hr_offices` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_hr_employees_hr_shifts_ShiftId` FOREIGN KEY (`ShiftId`) REFERENCES `hr_shifts` (`Id`) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS `hr_punches` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `EmployeeId` int NOT NULL,
    `Day` date NOT NULL,
    `CheckIn` tinyint(1) NOT NULL,
    `At` datetime(6) NOT NULL,
    `DistanceMeters` int NOT NULL,
    `RequestId` varchar(36) NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    `Photo` longblob NULL,
    PRIMARY KEY (`Id`),
    KEY `IX_hr_punches_Day_EmployeeId` (`Day`, `EmployeeId`),
    UNIQUE KEY `IX_hr_punches_EmployeeId_RequestId` (`EmployeeId`, `RequestId`),
    CONSTRAINT `FK_hr_punches_hr_employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `hr_employees` (`Id`) ON DELETE RESTRICT
);

SET @punch_photo_upgrade = IF(EXISTS (
    SELECT 1 FROM information_schema.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'hr_punches' AND COLUMN_NAME = 'Photo'
), 'SELECT 1', 'ALTER TABLE hr_punches ADD COLUMN Photo longblob NULL');
PREPARE upgrade_punch_photo FROM @punch_photo_upgrade;
EXECUTE upgrade_punch_photo;
DEALLOCATE PREPARE upgrade_punch_photo;

-- Upgrade the original employee table without changing existing assignments.
SET @role_upgrade = IF(EXISTS (
    SELECT 1 FROM information_schema.COLUMNS
    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'hr_employees' AND COLUMN_NAME = 'JobRoleId'
), 'SELECT 1', 'ALTER TABLE hr_employees
    ADD COLUMN JobRoleId int NULL,
    ADD INDEX IX_hr_employees_JobRoleId (JobRoleId),
    ADD CONSTRAINT FK_hr_employees_hr_job_roles_JobRoleId
        FOREIGN KEY (JobRoleId) REFERENCES hr_job_roles(Id) ON DELETE RESTRICT');
PREPARE upgrade_employee_roles FROM @role_upgrade;
EXECUTE upgrade_employee_roles;
DEALLOCATE PREPARE upgrade_employee_roles;

-- Seed only an empty catalog so renamed and custom roles survive reruns.
INSERT INTO hr_job_roles (Id, Name)
SELECT defaults.Id, defaults.Name FROM (
    SELECT 1 AS Id, 'HR' AS Name
    UNION ALL SELECT 2, 'Sales'
    UNION ALL SELECT 3, 'Developer'
) AS defaults
LEFT JOIN hr_job_roles AS existing ON TRUE
WHERE existing.Id IS NULL;

-- Optional staff details and protected enrollment reference.
CREATE TABLE IF NOT EXISTS hr_employee_details (
    EmployeeId int NOT NULL PRIMARY KEY,
    Code varchar(40) NULL UNIQUE,
    Mobile varchar(32) NULL,
    Manager varchar(100) NULL,
    EmploymentType varchar(50) NULL,
    Joined date NULL,
    BirthDate date NULL,
    Address varchar(300) NULL,
    EmergencyContact varchar(100) NULL,
    EmergencyPhone varchar(32) NULL,
    ProtectedFace longblob NULL,
    EnrolledUtc datetime(6) NULL,
    EnrolledBy longtext NULL,
    FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS hr_manual_entries (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    PunchId int NOT NULL UNIQUE,
    ApprovedBy varchar(255) NOT NULL,
    Reason varchar(300) NOT NULL,
    FOREIGN KEY (PunchId) REFERENCES hr_punches(Id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS hr_face_audit (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL,
    Actor VARCHAR(255) NOT NULL, Action VARCHAR(40) NOT NULL, Reason VARCHAR(300) NULL,
    AtUtc DATETIME(6) NOT NULL, INDEX (EmployeeId, AtUtc)
);

CREATE TABLE IF NOT EXISTS hr_attendance_corrections (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    PunchId int NOT NULL,
    OriginalAt datetime(6) NOT NULL,
    CorrectedAt datetime(6) NOT NULL,
    OriginalCheckIn tinyint(1) NOT NULL,
    CorrectedCheckIn tinyint(1) NOT NULL,
    Reason varchar(500) NOT NULL,
    RequestedBy varchar(255) NOT NULL,
    ApproverId varchar(255) NULL,
    Status varchar(20) NOT NULL,
    RequestedUtc datetime(6) NOT NULL,
    ApprovedUtc datetime(6) NULL,
    INDEX IX_attendance_correction_punch (PunchId),
    CONSTRAINT FK_attendance_correction_punch FOREIGN KEY (PunchId) REFERENCES hr_punches(Id) ON DELETE RESTRICT
);

CREATE TABLE IF NOT EXISTS hr_attendance_requests (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    EmployeeId int NOT NULL,
    Type varchar(40) NOT NULL,
    RequestDate date NOT NULL,
    RequestedPunchAt datetime(6) NULL,
    Reason varchar(500) NOT NULL,
    Status varchar(20) NOT NULL,
    SubmittedBy varchar(255) NOT NULL,
    ReviewedBy varchar(255) NULL,
    SubmittedUtc datetime(6) NOT NULL,
    ReviewedUtc datetime(6) NULL,
    INDEX IX_attendance_request_employee_date (EmployeeId, RequestDate),
    CONSTRAINT FK_attendance_request_employee FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
);

CREATE TABLE IF NOT EXISTS hr_attendance_statuses (
    Id int NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Code varchar(40) NOT NULL UNIQUE,
    Name varchar(80) NOT NULL,
    Active tinyint(1) NOT NULL DEFAULT 1,
    Description varchar(500) NULL
);

INSERT IGNORE INTO hr_attendance_statuses (Code, Name, Active) VALUES
('Present','Present',1),('Absent','Absent',1),('HalfDay','Half Day',1),
('OnLeave','On Leave',1),('Holiday','Holiday',1),('WeeklyOff','Weekly Off',1),
('Late','Late',1),('WorkFromHome','Work From Home',1),('PendingVerification','Pending Verification',1);


-- ===== database\001_access_management.sql =====
-- Apply after attendance.sql in the Identity database using a migration account.
CREATE TABLE IF NOT EXISTS hr_employee_companies (
 EmployeeId INT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
INSERT INTO hr_employee_companies (EmployeeId,Company)
SELECT e.Id,'WhitehatOne' FROM hr_employees e LEFT JOIN hr_employee_companies c ON c.EmployeeId=e.Id
WHERE c.EmployeeId IS NULL;
CREATE TABLE IF NOT EXISTS hr_access_records (
 Id INT PRIMARY KEY AUTO_INCREMENT, Page VARCHAR(32) NOT NULL, Name VARCHAR(120) NOT NULL,
 Code VARCHAR(64), Description VARCHAR(500), Company VARCHAR(100) NOT NULL,
 Priority INT NOT NULL DEFAULT 0, IsSystem BOOLEAN NOT NULL DEFAULT FALSE,
 Active BOOLEAN NOT NULL DEFAULT TRUE, Archived BOOLEAN NOT NULL DEFAULT FALSE,
 RoleId INT, PermissionId INT, ResponsibilityId INT, EmployeeId INT, ManagerId INT,
 Module VARCHAR(32), Action VARCHAR(16), Scope VARCHAR(24), Department VARCHAR(100),
 Designation VARCHAR(100), Category VARCHAR(100), Frequency VARCHAR(16), Outcome VARCHAR(500),
 Kpi VARCHAR(200), EffectiveDate DATETIME, Revision INT NOT NULL,
 CreatedBy VARCHAR(255) NOT NULL, UpdatedBy VARCHAR(255) NOT NULL, CreatedAt DATETIME(6) NOT NULL, UpdatedAt DATETIME(6) NOT NULL,
 UNIQUE KEY uq_access_code(Page,Company,Code), INDEX ix_access_list(Page,Archived,Name),
 INDEX ix_access_employee(EmployeeId,Page,Active,Archived),
 FOREIGN KEY(RoleId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(PermissionId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ResponsibilityId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT,
 FOREIGN KEY(EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY(ManagerId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_access_audit (
 Id BIGINT PRIMARY KEY AUTO_INCREMENT, RecordId INT NOT NULL, Actor VARCHAR(255) NOT NULL,
 Operation VARCHAR(24) NOT NULL, At DATETIME(6) NOT NULL, BeforeJson LONGTEXT, AfterJson LONGTEXT NOT NULL,
 INDEX ix_access_audit(RecordId,Id), FOREIGN KEY(RecordId) REFERENCES hr_access_records(Id)
) ENGINE=InnoDB;
-- Use a runtime DB principal without DDL, TRIGGER or DROP privileges.
DROP TRIGGER IF EXISTS hr_access_audit_no_update;
CREATE TRIGGER hr_access_audit_no_update BEFORE UPDATE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
DROP TRIGGER IF EXISTS hr_access_audit_no_delete;
CREATE TRIGGER hr_access_audit_no_delete BEFORE DELETE ON hr_access_audit FOR EACH ROW
 SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Access audit events are immutable';
INSERT INTO hr_access_records(Page,Name,Code,Description,Company,IsSystem,Revision,CreatedBy,UpdatedBy,CreatedAt,UpdatedAt)
SELECT 'roles','Super Admin','SUPERADMIN','Protected Identity administrator','WhitehatOne',TRUE,1,'migration','migration',UTC_TIMESTAMP(6),UTC_TIMESTAMP(6)
WHERE NOT EXISTS (SELECT 1 FROM hr_access_records WHERE Page='roles' AND Company='WhitehatOne' AND Code='SUPERADMIN');


-- ===== database\002_organisation_workforce.sql =====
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



-- ===== database\003_leave_holiday_management.sql =====
-- Apply after 001_access_management.sql and 002_organisation_workforce.sql.
CREATE TABLE IF NOT EXISTS hr_leave_types (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Company VARCHAR(100) NOT NULL,
    Code VARCHAR(40) NOT NULL,
    Name VARCHAR(120) NOT NULL,
    Paid BOOLEAN NOT NULL DEFAULT TRUE,
    Active BOOLEAN NOT NULL DEFAULT TRUE,
    UNIQUE KEY uq_leave_type_company_code (Company, Code),
    UNIQUE KEY uq_leave_type_company_name (Company, Name)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_leave_policies (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    LeaveTypeId INT NOT NULL,
    EffectiveFrom DATE NOT NULL,
    EffectiveTo DATE NULL,
    AccrualMethod VARCHAR(20) NOT NULL,
    AccrualAmount DECIMAL(8,3) NOT NULL DEFAULT 0,
    AnnualEntitlement DECIMAL(8,3) NOT NULL DEFAULT 0,
    CarryForwardLimit DECIMAL(8,3) NOT NULL DEFAULT 0,
    ProbationAllowed BOOLEAN NOT NULL DEFAULT FALSE,
    AllowHalfDay BOOLEAN NOT NULL DEFAULT FALSE,
    MaxConsecutiveDays DECIMAL(8,3) NULL,
    SandwichRule VARCHAR(20) NOT NULL DEFAULT 'None',
    Active BOOLEAN NOT NULL DEFAULT TRUE,
    RevisedFrom BIGINT NULL,
    INDEX ix_leave_policy_type_effective (LeaveTypeId, EffectiveFrom),
    CONSTRAINT fk_leave_policy_type FOREIGN KEY (LeaveTypeId) REFERENCES hr_leave_types(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_policy_revision FOREIGN KEY (RevisedFrom) REFERENCES hr_leave_policies(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_leave_entitlements (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    EmployeeId INT NOT NULL,
    LeaveTypeId INT NOT NULL,
    PolicyId BIGINT NOT NULL,
    PeriodYear INT NOT NULL,
    Entitled DECIMAL(8,3) NOT NULL,
    INDEX ix_leave_entitlement_employee_period (EmployeeId, PeriodYear),
    CONSTRAINT fk_leave_entitlement_employee FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_entitlement_type FOREIGN KEY (LeaveTypeId) REFERENCES hr_leave_types(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_entitlement_policy FOREIGN KEY (PolicyId) REFERENCES hr_leave_policies(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_leave_ledger (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    EmployeeId INT NOT NULL,
    LeaveTypeId INT NOT NULL,
    EntryDate DATE NOT NULL,
    EntryType VARCHAR(20) NOT NULL,
    Days DECIMAL(8,3) NOT NULL,
    BalanceAfter DECIMAL(8,3) NOT NULL,
    ReferenceType VARCHAR(30) NOT NULL,
    ReferenceId BIGINT NULL,
    Actor VARCHAR(255) NOT NULL,
    CreatedUtc DATETIME(6) NOT NULL,
    INDEX ix_leave_ledger_employee_type_date (EmployeeId, LeaveTypeId, EntryDate),
    CONSTRAINT fk_leave_ledger_employee FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_ledger_type FOREIGN KEY (LeaveTypeId) REFERENCES hr_leave_types(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_leave_applications (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    EmployeeId INT NOT NULL,
    LeaveTypeId INT NOT NULL,
    StartDate DATE NOT NULL,
    EndDate DATE NOT NULL,
    RequestedDays DECIMAL(8,3) NOT NULL,
    HalfDay BOOLEAN NOT NULL DEFAULT FALSE,
    Reason VARCHAR(1000) NULL,
    DocumentRecordId INT NULL,
    Status VARCHAR(20) NOT NULL,
    SubmittedUtc DATETIME(6) NOT NULL,
    INDEX ix_leave_application_employee_dates (EmployeeId, StartDate, EndDate),
    CONSTRAINT fk_leave_application_employee FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_application_type FOREIGN KEY (LeaveTypeId) REFERENCES hr_leave_types(Id) ON DELETE RESTRICT,
    CONSTRAINT fk_leave_application_document FOREIGN KEY (DocumentRecordId) REFERENCES hr_access_records(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_leave_approvals (
    Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    ApplicationId BIGINT NOT NULL,
    Level INT NOT NULL,
    ApproverId VARCHAR(255) NOT NULL,
    Status VARCHAR(20) NOT NULL,
    DecisionUtc DATETIME(6) NULL,
    Comment VARCHAR(1000) NULL,
    INDEX ix_leave_approval_application_level (ApplicationId, Level),
    CONSTRAINT fk_leave_approval_application FOREIGN KEY (ApplicationId) REFERENCES hr_leave_applications(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_holidays (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    Company VARCHAR(100) NOT NULL,
    Name VARCHAR(120) NOT NULL,
    HolidayDate DATE NOT NULL,
    Restricted BOOLEAN NOT NULL DEFAULT FALSE,
    Active BOOLEAN NOT NULL DEFAULT TRUE,
    UNIQUE KEY uq_holiday_company_date_name (Company, HolidayDate, Name)
) ENGINE=InnoDB;

INSERT INTO hr_leave_types (Company, Code, Name, Paid, Active) VALUES
('WhitehatOne','CL','Casual Leave',TRUE,TRUE),
('WhitehatOne','SL','Sick Leave',TRUE,TRUE),
('WhitehatOne','EL','Earned Leave',TRUE,TRUE),
('WhitehatOne','UL','Unpaid Leave',FALSE,TRUE),
('WhitehatOne','ML','Maternity Leave',TRUE,TRUE),
('WhitehatOne','PL','Paternity Leave',TRUE,TRUE)
ON DUPLICATE KEY UPDATE Name=VALUES(Name), Paid=VALUES(Paid), Active=VALUES(Active);


-- ===== database\004_payroll_management.sql =====
-- Apply after organisation, workforce and leave migrations.
CREATE TABLE IF NOT EXISTS hr_payroll_components (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 Code VARCHAR(40) NOT NULL, Name VARCHAR(120) NOT NULL, Kind VARCHAR(20) NOT NULL,
 Calculation VARCHAR(20) NOT NULL, Value DECIMAL(16,2) NOT NULL DEFAULT 0,
 TaxablePercent DECIMAL(16,2) NOT NULL DEFAULT 100, Active BOOLEAN NOT NULL DEFAULT TRUE,
 UNIQUE KEY uq_payroll_component (Company,Code)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_structures (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 Name VARCHAR(120) NOT NULL, Frequency VARCHAR(20) NOT NULL, Active BOOLEAN NOT NULL DEFAULT TRUE,
 UNIQUE KEY uq_payroll_structure (Company,Name)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_structure_lines (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, StructureId INT NOT NULL, ComponentId INT NOT NULL,
 AmountOrPercent DECIMAL(16,2) NOT NULL, MinAmount DECIMAL(16,2) NULL, MaxAmount DECIMAL(16,2) NULL,
 SortOrder INT NOT NULL DEFAULT 0,
 UNIQUE KEY uq_structure_component (StructureId,ComponentId),
 FOREIGN KEY (StructureId) REFERENCES hr_payroll_structures(Id) ON DELETE RESTRICT,
 FOREIGN KEY (ComponentId) REFERENCES hr_payroll_components(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_employee_salaries (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, StructureId INT NOT NULL,
 AnnualCtc DECIMAL(16,2) NOT NULL, EffectiveFrom DATE NOT NULL, EffectiveTo DATE NULL,
 RevisionReason VARCHAR(500) NULL,
 INDEX ix_employee_salary_effective (EmployeeId,EffectiveFrom),
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY (StructureId) REFERENCES hr_payroll_structures(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_periods (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 Period VARCHAR(7) NOT NULL, StartDate DATE NOT NULL, EndDate DATE NOT NULL,
 Status VARCHAR(20) NOT NULL DEFAULT 'Open',
 UNIQUE KEY uq_payroll_period (Company,Period)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_runs (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, PeriodId INT NOT NULL,
 Status VARCHAR(20) NOT NULL DEFAULT 'Draft', CreatedUtc DATETIME(6) NOT NULL,
 CreatedBy VARCHAR(255) NOT NULL, ApprovedBy VARCHAR(255) NULL, ApprovedUtc DATETIME(6) NULL,
 PaidBy VARCHAR(255) NULL, PaidUtc DATETIME(6) NULL,
 FOREIGN KEY (PeriodId) REFERENCES hr_payroll_periods(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_run_lines (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, RunId BIGINT NOT NULL, EmployeeId INT NOT NULL,
 GrossPay DECIMAL(16,2) NOT NULL, TotalEarnings DECIMAL(16,2) NOT NULL,
 TotalDeductions DECIMAL(16,2) NOT NULL, NetPay DECIMAL(16,2) NOT NULL,
 AttendanceAdjustment DECIMAL(16,2) NOT NULL, LeaveAdjustment DECIMAL(16,2) NOT NULL,
 OvertimePay DECIMAL(16,2) NOT NULL, CalculationJson LONGTEXT NOT NULL,
 UNIQUE KEY uq_payroll_run_employee (RunId,EmployeeId),
 FOREIGN KEY (RunId) REFERENCES hr_payroll_runs(Id) ON DELETE RESTRICT,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_payroll_audit (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, RunId BIGINT NULL,
 Actor VARCHAR(255) NOT NULL, Action VARCHAR(40) NOT NULL,
 Details VARCHAR(4000) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 INDEX ix_payroll_audit_run (RunId)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_statutory_rules (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Company VARCHAR(100) NOT NULL,
 ContributionCode VARCHAR(30) NOT NULL, Name VARCHAR(40) NOT NULL,
 EffectiveFrom DATE NOT NULL, EffectiveTo DATE NULL, RuleJson LONGTEXT NOT NULL,
 SourceReference VARCHAR(255) NOT NULL, ApprovedBy VARCHAR(255) NOT NULL,
 Active BOOLEAN NOT NULL DEFAULT TRUE,
 INDEX ix_statutory_rule_effective (Company,ContributionCode,EffectiveFrom)
) ENGINE=InnoDB;


-- ===== database\005_performance_management.sql =====
-- Apply after organisation/workforce migrations.
CREATE TABLE IF NOT EXISTS hr_kra_categories (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(120) NOT NULL,
 Company VARCHAR(100) NOT NULL DEFAULT 'WhitehatOne', Description VARCHAR(500) NULL,
 Active BOOLEAN NOT NULL DEFAULT TRUE, UNIQUE KEY uq_kra_company_name (Company,Name)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_performance_kpis (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Title VARCHAR(120) NOT NULL,
 Description VARCHAR(1000) NULL, Unit VARCHAR(40) NOT NULL, Target DECIMAL(18,4) NOT NULL,
 Weightage DECIMAL(18,4) NOT NULL, Frequency VARCHAR(20) NOT NULL,
 CalculationMethod VARCHAR(30) NOT NULL, MeasurementType VARCHAR(20) NOT NULL,
 KraCategoryId INT NULL, ResponsibilityId INT NULL, Department VARCHAR(100) NULL, Role VARCHAR(100) NULL,
 Active BOOLEAN NOT NULL DEFAULT TRUE,
 INDEX ix_performance_kpi_department (Department),
 FOREIGN KEY (KraCategoryId) REFERENCES hr_kra_categories(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_performance_assignments (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL, KpiId INT NOT NULL,
 Target DECIMAL(18,4) NOT NULL, Weightage DECIMAL(18,4) NOT NULL,
 ReviewerId VARCHAR(255) NOT NULL, EffectiveFrom DATE NOT NULL, EffectiveTo DATE NULL,
 Status VARCHAR(20) NOT NULL DEFAULT 'Assigned', ChangeReason VARCHAR(500) NULL,
 INDEX ix_performance_assignment_employee (EmployeeId,EffectiveFrom),
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY (KpiId) REFERENCES hr_performance_kpis(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_performance_records (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, AssignmentId BIGINT NOT NULL,
 PeriodStart DATE NOT NULL, PeriodEnd DATE NOT NULL, Actual DECIMAL(18,4) NULL,
 EmployeeRating DECIMAL(18,4) NULL, ManagerRating DECIMAL(18,4) NULL,
 CalculatedScore DECIMAL(18,4) NULL, EmployeeComment VARCHAR(1000) NULL,
 ManagerComment VARCHAR(1000) NULL, Status VARCHAR(20) NOT NULL DEFAULT 'Draft',
 SubmittedUtc DATETIME(6) NULL, ApprovedUtc DATETIME(6) NULL, ApprovedBy VARCHAR(255) NULL,
 FOREIGN KEY (AssignmentId) REFERENCES hr_performance_assignments(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_performance_cycles (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(120) NOT NULL,
 StartDate DATE NOT NULL, EndDate DATE NOT NULL, Status VARCHAR(20) NOT NULL DEFAULT 'Draft'
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS hr_performance_pips (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL,
 ReviewerId VARCHAR(255) NOT NULL, ExpectedImprovement VARCHAR(1000) NOT NULL,
 Actions VARCHAR(1000) NULL, StartDate DATE NOT NULL, EndDate DATE NOT NULL,
 Status VARCHAR(20) NOT NULL DEFAULT 'Active',
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;


-- ===== database\006_task_project_work_management.sql =====
-- Apply after organisation/workforce migrations.
CREATE TABLE IF NOT EXISTS hr_work_projects (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(150) NOT NULL,
 Description VARCHAR(2000) NULL, Company VARCHAR(100) NOT NULL DEFAULT 'WhitehatOne',
 Status VARCHAR(20) NOT NULL DEFAULT 'Active', StartDate DATE NULL, DueDate DATE NULL
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_project_members (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, ProjectId INT NOT NULL, EmployeeId INT NOT NULL,
 Role VARCHAR(30) NOT NULL DEFAULT 'Member', Status VARCHAR(20) NOT NULL DEFAULT 'Active',
 UNIQUE KEY uq_project_member (ProjectId,EmployeeId),
 FOREIGN KEY (ProjectId) REFERENCES hr_work_projects(Id) ON DELETE RESTRICT,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_task_categories (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(100) NOT NULL,
 Company VARCHAR(100) NOT NULL DEFAULT 'WhitehatOne', Active BOOLEAN NOT NULL DEFAULT TRUE
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_tasks (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, Title VARCHAR(200) NOT NULL,
 Description VARCHAR(4000) NULL, ProjectId INT NULL, CategoryId INT NULL,
 AssignedEmployeeId INT NOT NULL, AssignedBy VARCHAR(255) NOT NULL,
 Department VARCHAR(100) NULL, Priority VARCHAR(20) NOT NULL DEFAULT 'Normal',
 StartDate DATE NULL, DueDate DATE NULL, EstimatedHours DECIMAL(8,2) NULL,
 ActualHours DECIMAL(8,2) NULL, Progress DECIMAL(5,2) NOT NULL DEFAULT 0,
 Status VARCHAR(20) NOT NULL DEFAULT 'Pending', ParentTaskId BIGINT NULL,
 RevisionToken VARCHAR(255) NOT NULL,
 INDEX ix_work_task_assignee_status (AssignedEmployeeId,Status),
 INDEX ix_work_task_due (DueDate),
 FOREIGN KEY (ProjectId) REFERENCES hr_work_projects(Id) ON DELETE RESTRICT,
 FOREIGN KEY (CategoryId) REFERENCES hr_work_task_categories(Id) ON DELETE RESTRICT,
 FOREIGN KEY (AssignedEmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT,
 FOREIGN KEY (ParentTaskId) REFERENCES hr_work_tasks(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_task_history (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, TaskId BIGINT NOT NULL,
 Actor VARCHAR(255) NOT NULL, Operation VARCHAR(40) NOT NULL,
 BeforeJson VARCHAR(4000) NULL, AfterJson VARCHAR(4000) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 INDEX ix_work_task_history_task (TaskId,AtUtc),
 FOREIGN KEY (TaskId) REFERENCES hr_work_tasks(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_task_comments (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, TaskId BIGINT NOT NULL,
 Actor VARCHAR(255) NOT NULL, Comment VARCHAR(2000) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY (TaskId) REFERENCES hr_work_tasks(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_task_attachments (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, TaskId BIGINT NOT NULL,
 FileName VARCHAR(255) NOT NULL, ContentType VARCHAR(100) NOT NULL, Content LONGBLOB NOT NULL,
 UploadedBy VARCHAR(255) NOT NULL, UploadedUtc DATETIME(6) NOT NULL,
 FOREIGN KEY (TaskId) REFERENCES hr_work_tasks(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_work_approvals (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, TaskId BIGINT NOT NULL,
 ApproverId VARCHAR(255) NOT NULL, Status VARCHAR(20) NOT NULL DEFAULT 'Pending',
 Comment VARCHAR(1000) NULL, DecisionUtc DATETIME(6) NULL,
 FOREIGN KEY (TaskId) REFERENCES hr_work_tasks(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;


-- ===== database\007_recruitment_hr_operations.sql =====
CREATE TABLE IF NOT EXISTS hr_candidates (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, Name VARCHAR(150) NOT NULL,
 Email VARCHAR(254) NOT NULL, Phone VARCHAR(32) NULL, ResumeFileName VARCHAR(255) NULL,
 ResumeContent LONGBLOB NULL, Status VARCHAR(30) NOT NULL DEFAULT 'ApplicationReceived',
 CreatedUtc DATETIME(6) NOT NULL, CreatedBy VARCHAR(255) NOT NULL,
 INDEX ix_candidate_email (Email)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_recruitment_openings (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Title VARCHAR(150) NOT NULL,
 Department VARCHAR(100) NOT NULL, Status VARCHAR(20) NOT NULL DEFAULT 'Open',
 Openings INT NOT NULL, TargetDate DATE NULL
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_candidate_applications (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, CandidateId BIGINT NOT NULL,
 OpeningId INT NOT NULL, Stage VARCHAR(30) NOT NULL DEFAULT 'ApplicationReceived',
 Notes VARCHAR(1000) NULL, AppliedUtc DATETIME(6) NOT NULL,
 FOREIGN KEY (CandidateId) REFERENCES hr_candidates(Id) ON DELETE RESTRICT,
 FOREIGN KEY (OpeningId) REFERENCES hr_recruitment_openings(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_onboarding_checklists (
 Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, Area VARCHAR(100) NOT NULL,
 Item VARCHAR(200) NOT NULL, Required BOOLEAN NOT NULL DEFAULT TRUE,
 Active BOOLEAN NOT NULL DEFAULT TRUE
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_requests (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeId INT NOT NULL,
 Category VARCHAR(50) NOT NULL, Priority VARCHAR(20) NOT NULL,
 Subject VARCHAR(200) NOT NULL, Description VARCHAR(4000) NULL,
 Status VARCHAR(20) NOT NULL DEFAULT 'Open', AssignedTo VARCHAR(255) NULL,
 Confidentiality VARCHAR(100) NULL, SubmittedUtc DATETIME(6) NOT NULL,
 ClosedUtc DATETIME(6) NULL,
 FOREIGN KEY (EmployeeId) REFERENCES hr_employees(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_request_comments (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, RequestId BIGINT NOT NULL,
 Actor VARCHAR(255) NOT NULL, Comment VARCHAR(4000) NOT NULL, AtUtc DATETIME(6) NOT NULL,
 FOREIGN KEY (RequestId) REFERENCES hr_requests(Id) ON DELETE RESTRICT
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_security_audit (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, EmployeeName VARCHAR(255) NULL,
 EmployeeCode VARCHAR(40) NULL, ActorUserId VARCHAR(64) NULL,
 Module VARCHAR(100) NOT NULL, Action VARCHAR(40) NOT NULL,
 Description VARCHAR(2000) NULL, EntityType VARCHAR(100) NULL, EntityId VARCHAR(100) NULL,
 Browser VARCHAR(100) NULL, Platform VARCHAR(100) NULL, IpAddress VARCHAR(45) NULL,
 Result VARCHAR(20) NULL, BeforeJsonRedacted VARCHAR(4000) NULL,
 AfterJsonRedacted VARCHAR(4000) NULL, AtUtc DATETIME(6) NOT NULL,
 ArchivedUtc DATETIME(6) NULL,
 INDEX ix_security_audit_at (AtUtc), INDEX ix_security_audit_module (Module)
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS hr_notifications (
 Id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY, RecipientUserId VARCHAR(255) NOT NULL,
 Title VARCHAR(200) NOT NULL, Message VARCHAR(2000) NULL, Link VARCHAR(500) NULL,
 `Read` BOOLEAN NOT NULL DEFAULT FALSE, CreatedUtc DATETIME(6) NOT NULL,
 INDEX ix_notification_recipient_read (RecipientUserId,`Read`)
) ENGINE=InnoDB;

