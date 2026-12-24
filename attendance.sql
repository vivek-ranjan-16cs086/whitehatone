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
