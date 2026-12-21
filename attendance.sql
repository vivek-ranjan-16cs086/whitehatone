CREATE TABLE `hr_offices` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Latitude` double NOT NULL,
    `Longitude` double NOT NULL,
    `RadiusMeters` int NOT NULL,
    PRIMARY KEY (`Id`)
);
CREATE TABLE `hr_shifts` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Name` longtext NOT NULL,
    `Start` time NOT NULL,
    `GraceMinutes` int NOT NULL,
    `HalfDayMinutes` int NOT NULL,
    `FullDayMinutes` int NOT NULL,
    `MultiplePunches` tinyint(1) NOT NULL,
    PRIMARY KEY (`Id`)
);
CREATE TABLE `hr_employees` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `Email` longtext NOT NULL,
    `Name` longtext NOT NULL,
    `Department` longtext NOT NULL,
    `Designation` longtext NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    `UserId` varchar(255) NOT NULL,
    `Revision` int NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_hr_employees_hr_offices_OfficeId` FOREIGN KEY (`OfficeId`) REFERENCES `hr_offices` (`Id`) ON DELETE RESTRICT,
    CONSTRAINT `FK_hr_employees_hr_shifts_ShiftId` FOREIGN KEY (`ShiftId`) REFERENCES `hr_shifts` (`Id`) ON DELETE RESTRICT
);
CREATE TABLE `hr_punches` (
    `Id` int NOT NULL AUTO_INCREMENT,
    `EmployeeId` int NOT NULL,
    `Day` date NOT NULL,
    `CheckIn` tinyint(1) NOT NULL,
    `At` datetime(6) NOT NULL,
    `DistanceMeters` int NOT NULL,
    `RequestId` varchar(36) NOT NULL,
    `OfficeId` int NOT NULL,
    `ShiftId` int NOT NULL,
    PRIMARY KEY (`Id`),
    CONSTRAINT `FK_hr_punches_hr_employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `hr_employees` (`Id`) ON DELETE RESTRICT
);
CREATE INDEX `IX_hr_employees_OfficeId` ON `hr_employees` (`OfficeId`);
CREATE INDEX `IX_hr_employees_ShiftId` ON `hr_employees` (`ShiftId`);
CREATE UNIQUE INDEX `IX_hr_employees_UserId` ON `hr_employees` (`UserId`);
CREATE INDEX `IX_hr_punches_Day_EmployeeId` ON `hr_punches` (`Day`, `EmployeeId`);
CREATE UNIQUE INDEX `IX_hr_punches_EmployeeId_RequestId` ON `hr_punches` (`EmployeeId`, `RequestId`);
