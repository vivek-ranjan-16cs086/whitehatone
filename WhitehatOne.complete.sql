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
-- Only Super Admin is a system role.
UPDATE hr_access_records SET IsSystem=FALSE,Revision=Revision+1 WHERE Page='roles' AND IsSystem AND Code<>'SUPERADMIN';
-- Module groups use the sidebar names; "People" is the former name of Employees.
UPDATE hr_access_records SET Category='Employees' WHERE Page='modules' AND Category='People';


-- ===== database\002_workforce.sql =====
-- Apply after 001_access_management.sql in the same database.
SET @ddl=IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='hr_access_records' AND COLUMN_NAME='OfficeId'),'SELECT 1','ALTER TABLE hr_access_records ADD COLUMN OfficeId INT NULL, ADD FOREIGN KEY (OfficeId) REFERENCES hr_offices(Id) ON DELETE RESTRICT');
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
        SELECT d.EmployeeId, CONCAT(COALESCE(c.Code,IF(COALESCE(m.Company,'WhitehatOne')='WhitehatOne','WHO','EMP')),'-',LPAD(d.EmployeeId,GREATEST(6,CHAR_LENGTH(d.EmployeeId)),'0'))
        FROM hr_employee_details d LEFT JOIN hr_employee_companies m ON m.EmployeeId=d.EmployeeId
        LEFT JOIN hr_access_records c ON c.Page='companies' AND c.Company=COALESCE(m.Company,'WhitehatOne')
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



-- ===== database\003_security_audit.sql =====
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

