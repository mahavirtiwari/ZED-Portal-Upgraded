-- V4 0131 (2026-12-03, the product owner approved "Contact person details" in MSME registration). Run on ZEDCS_V2_LIVE.
-- Additive and safe to re-run.
--
-- Columns on the legacy unit table dbo.Msme (new fields about an existing record; no V4 side table):
--   ContactPersonName         the contact person the unit gave at registration (web step 2 pop-up, ZED MSME app e-mail screen)
--   ContactPersonDesignation  that person's designation
--   ContactPersonMobile       10 digits, as the Udyam step checks a mobile
--   ContactPersonEmail        the e-mail verified by OTP at registration (the pledge e-mail, PledgeEmailId). The pages show
--                             the current PledgeEmailId as the contact e-mail (the owner: "contact and pledge e-mail are
--                             the same"); this column keeps the address given at registration
-- All NULL for units registered before 0131 and for registrations from app builds that do not send them. The portal writes
-- them with an UPDATE by ZedId right after SP_MSME_INSERT_UDYAM_DETAILS (the procedure is not changed).
--
-- Checked on a migrated copy (2026-12-03): no trigger on dbo.Msme; the procedures that copy Msme rows
-- (SP_MSME_DISABLE_PLANT -> MsmeDeletedRecords, SP_MSME_REVERT_DISABLED_PLANT -> Msme, SP_MSME_UPDATE_PROFILE and
-- SP_MSME_UPDATE_UDYAM_DETAILS -> MsmeUpdatedRecords) and SP_MSME_INSERT_UDYAM_DETAILS name their columns, so the new
-- columns do not break them.
--
-- 2026-12-03 (the product owner: "Keep restoring"): a deactivated unit keeps its contact person when it is restored. The
-- same four columns on dbo.MsmeDeletedRecords, and the two procedures that move the unit carry them:
--   SP_MSME_DISABLE_PLANT          (the staff "IN-ACTIVE MSME") copies them into MsmeDeletedRecords
--   SP_MSME_REVERT_DISABLED_PLANT  (run in the database to restore a unit) copies them back into Msme
-- Both procedures are the production text (database/schema/01_ZEDCS_V2_LIVE.sql; no earlier migration changed them) with
-- only the four columns added to their Msme / MsmeDeletedRecords column lists; nothing else changes.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET NOCOUNT ON;
GO
IF DB_NAME() <> N'ZEDCS_V2_LIVE'
    THROW 50131, '0131 runs on ZEDCS_V2_LIVE.', 1;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonName') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonName nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonDesignation') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonDesignation nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonMobile') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonMobile varchar(10) NULL;
GO
IF COL_LENGTH('dbo.Msme', 'ContactPersonEmail') IS NULL
    ALTER TABLE dbo.Msme ADD ContactPersonEmail varchar(200) NULL;
GO
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'ContactPersonName') IS NULL
    ALTER TABLE dbo.MsmeDeletedRecords ADD ContactPersonName nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'ContactPersonDesignation') IS NULL
    ALTER TABLE dbo.MsmeDeletedRecords ADD ContactPersonDesignation nvarchar(150) NULL;
GO
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'ContactPersonMobile') IS NULL
    ALTER TABLE dbo.MsmeDeletedRecords ADD ContactPersonMobile varchar(10) NULL;
GO
IF COL_LENGTH('dbo.MsmeDeletedRecords', 'ContactPersonEmail') IS NULL
    ALTER TABLE dbo.MsmeDeletedRecords ADD ContactPersonEmail varchar(200) NULL;
GO
CREATE OR ALTER PROC [dbo].[SP_MSME_DISABLE_PLANT]
(
	@ZedId varchar(100) = NULL,
	@UserId varchar(50) = NULL,
	@RoleId	varchar(50) = NULL,
	@DisableRemarks varchar(2000) = NULL
	
)
AS


BEGIN

	IF @RoleId=10 
	BEGIN

		BEGIN TRY
			BEGIN TRAN

			declare @UdyogAadharNo varchar(50) = NULL,
			@PAddress varchar(500) = NULL
			select @UdyogAadharNo=B.UdyogAadharNo, @PAddress=M.PAddress from Msme M inner join MsmeBasicInformation B on (M.ZedId=B.ZedId) where M.ZedId=@ZedId

	insert into MsmeDeletedRecords 
		  (MsmeId,ZedId,StateId,StateName,DistrictId,DistrictName,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,EnterpriseType,EnterpriseTypee,MobileNo,EmailId,ApplicationId
		  ,UamNumber,PFlat,PBuilding,PRoad,PArea,PCity,PAddress,PPin,PStateId,PStateName,PLgDistrictCode,PDistrictName,PPlantDetailId,Activity,TwoDigitActivity,FourDigitActivity,FiveDigitActivity
		  ,ActivityDetailId,PledgeEmailId,IsBronzePaymentDone,IsSilverPaymentDone,IsGoldPaymentDone,IsCouponUsed,PledgeCertificateNo,RegistrationType,IncorporationDate,WhetherProdCommenced
		  ,PlantIdNo,PUnitName,PUnitIdNo,CreatedDate,RegistrationFrom,FinancialAssistanceStatus,WashWebinarCertificateNo,WashCertificateNo,QrCodeNo,ContactPersonName,ContactPersonDesignation,ContactPersonMobile,ContactPersonEmail,DisableRemarks, DisabledBy, DisabledRole)

	SELECT MsmeId,ZedId,StateId,StateName,DistrictId,DistrictName,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,EnterpriseType,EnterpriseTypee,MobileNo,EmailId,ApplicationId
		  ,UamNumber,PFlat,PBuilding,PRoad,PArea,PCity,PAddress,PPin,PStateId,PStateName,PLgDistrictCode,PDistrictName,PPlantDetailId,Activity,TwoDigitActivity,FourDigitActivity,FiveDigitActivity
		  ,ActivityDetailId,PledgeEmailId,IsBronzePaymentDone,IsSilverPaymentDone,IsGoldPaymentDone,IsCouponUsed,PledgeCertificateNo,RegistrationType,IncorporationDate,WhetherProdCommenced
		  ,PlantIdNo,PUnitName,PUnitIdNo,CreatedDate,RegistrationFrom,FinancialAssistanceStatus,WashWebinarCertificateNo,WashCertificateNo,QrCodeNo,ContactPersonName,ContactPersonDesignation,ContactPersonMobile,ContactPersonEmail,@DisableRemarks, @UserId, @RoleId 
		  FROM MSME where ZedId=@ZedId

		 
	
	INSERT INTO MsmeBasicInformationDeletedRecords(
		   Id,MsmeId,ApplicationId,UdyogAadharNo,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,SocialCategory,SocialCategoryName,Gender,PH,PanNo,Address,StateId,StateName,DistrictId
		  ,DistrictName,LgDistrictCode,Pincode,MobileNo,EmailId,MajorActivity,MajorActivityName,EnterpriseType,EnterpriseTypee,CommmenceDate,PreviousEMType,PreviousEMNumber,TotalEmp,InvestmentCost
		  ,DicName,AppliedDate,ZedId,LastestCertification,ReCertification)

	SELECT Id,MsmeId,ApplicationId,UdyogAadharNo,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,SocialCategory,SocialCategoryName,Gender,PH,PanNo,Address,StateId,StateName,DistrictId
		  ,DistrictName,LgDistrictCode,Pincode,MobileNo,EmailId,MajorActivity,MajorActivityName,EnterpriseType,EnterpriseTypee,CommmenceDate,PreviousEMType,PreviousEMNumber,TotalEmp,InvestmentCost
		  ,DicName,AppliedDate,ZedId,LastestCertification,ReCertification FROM MsmeBasicInformation where ZedId=@ZedId

		  

	INSERT INTO MsmeCertificationsDeletedRecords(
		   Id,ZedId,Certification,AuditsConducted,DomesticCustomers,InternationalCustomers,RawMaterialImported,OutsourcedProcesses,EnergySources,EvidenceSubmissionDate,CertificationBodyUserId
		  ,AcceptOrRejectDate,ReasonForRejection,DesktopAssessorId,SiteAssessorId,CoAssessorId,ModeOfAssessment,AssessmentDate,DesktopAccepted,DesktopAcceptOrRejectDate,DesktopReasonForRejection
		  ,NcCount,CertificationStatus,CertificationStatusDate,DaCertificateNo,SaCertificateNo,AssessorRemarks,NcStatus,Nc1Status,Nc2Status,Nc3Status,Nc4Status,Nc5Status,SaAssessorRemarks
		  ,IsSaVerified,IsSaSelfieSubmitted,SaAuditsConducted,SaDomesticCustomers,SaInternationalCustomers,SaRawMaterialImported,SaOutsourcedProcesses,SaEnergySources,CreatedDate,JoinRoomStatus
		  ,QrCodeSeqNo,NcFinalClosureDt)

	SELECT Id,ZedId,Certification,AuditsConducted,DomesticCustomers,InternationalCustomers,RawMaterialImported,OutsourcedProcesses,EnergySources,EvidenceSubmissionDate,CertificationBodyUserId
		  ,AcceptOrRejectDate,ReasonForRejection,DesktopAssessorId,SiteAssessorId,CoAssessorId,ModeOfAssessment,AssessmentDate,DesktopAccepted,DesktopAcceptOrRejectDate,DesktopReasonForRejection
		  ,NcCount,CertificationStatus,CertificationStatusDate,DaCertificateNo,SaCertificateNo,AssessorRemarks,NcStatus,Nc1Status,Nc2Status,Nc3Status,Nc4Status,Nc5Status,SaAssessorRemarks
		  ,IsSaVerified,IsSaSelfieSubmitted,SaAuditsConducted,SaDomesticCustomers,SaInternationalCustomers,SaRawMaterialImported,SaOutsourcedProcesses,SaEnergySources,CreatedDate,JoinRoomStatus
		  ,QrCodeSeqNo,NcFinalClosureDt FROM MsmeCertifications where ZedId=@ZedId


		  UPDATE Users SET IsActive=0 where UserId=@ZedId

		  DELETE FROM Msme where ZedId=@ZedId
		  DELETE FROM MsmeBasicInformation where ZedId=@ZedId
		  DELETE FROM MsmeCertifications where ZedId=@ZedId	

		  ------ UPDATING THE DUPLICATE COUNTS IF ANY FOR THIS ZEDID BASED ON UDYAM NUMBER ---------
		  EXEC [SP_MSME_DUPLICATE_UDYAM_PADDRESS_COUNTS_UPDATE] @UdyogAadharNo, @PAddress

			COMMIT TRAN

		  END TRY

     BEGIN CATCH
             ROLLBACK TRAN
			 UPDATE DummyUsersForError SET IsActive='ABC' where UserId='ZEDMSME000112'

     END CATCH

	 END
	 ELSE
	 BEGIN
		insert into DisabledFromIosHistory (ZedId)
		values (@ZedId)

	 END



END
GO
CREATE OR ALTER PROC [dbo].[SP_MSME_REVERT_DISABLED_PLANT]
(
	@ZedId varchar(100) = NULL,
	@UserId varchar(50) = NULL,
	@RoleId	varchar(50) = NULL,
	@DisableRemarks varchar(2000) = NULL
	
)
AS


BEGIN
	

		UPDATE MsmeDeletedRecords set RevertToLive='Yes' where ZedId=@ZedId 

	insert into Msme 
		  (MsmeId,ZedId,StateId,StateName,DistrictId,DistrictName,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,EnterpriseType,EnterpriseTypee,MobileNo,EmailId,ApplicationId
		  ,UamNumber,PFlat,PBuilding,PRoad,PArea,PCity,PAddress,PPin,PStateId,PStateName,PLgDistrictCode,PDistrictName,PPlantDetailId,Activity,TwoDigitActivity,FourDigitActivity,FiveDigitActivity
		  ,ActivityDetailId,PledgeEmailId,IsBronzePaymentDone,IsSilverPaymentDone,IsGoldPaymentDone,IsCouponUsed,PledgeCertificateNo,RegistrationType,IncorporationDate,WhetherProdCommenced
		  ,PlantIdNo,PUnitName,PUnitIdNo,CreatedDate,RegistrationFrom,FinancialAssistanceStatus,WashWebinarCertificateNo,WashCertificateNo,QrCodeNo,ContactPersonName,ContactPersonDesignation,ContactPersonMobile,ContactPersonEmail)

	SELECT top 1 MsmeId,ZedId,StateId,StateName,DistrictId,DistrictName,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,EnterpriseType,EnterpriseTypee,MobileNo,EmailId,ApplicationId
		  ,UamNumber,PFlat,PBuilding,PRoad,PArea,PCity,PAddress,PPin,PStateId,PStateName,PLgDistrictCode,PDistrictName,PPlantDetailId,Activity,TwoDigitActivity,FourDigitActivity,FiveDigitActivity
		  ,ActivityDetailId,PledgeEmailId,IsBronzePaymentDone,IsSilverPaymentDone,IsGoldPaymentDone,IsCouponUsed,PledgeCertificateNo,RegistrationType,IncorporationDate,WhetherProdCommenced
		  ,PlantIdNo,PUnitName,PUnitIdNo,CreatedDate,RegistrationFrom,FinancialAssistanceStatus,WashWebinarCertificateNo,WashCertificateNo,QrCodeNo,ContactPersonName,ContactPersonDesignation,ContactPersonMobile,ContactPersonEmail 
		  FROM MsmeDeletedRecords where ZedId=@ZedId

		 
	
	INSERT INTO MsmeBasicInformation(
		   MsmeId,ApplicationId,UdyogAadharNo,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,SocialCategory,SocialCategoryName,Gender,PH,PanNo,Address,StateId,StateName,DistrictId
		  ,DistrictName,LgDistrictCode,Pincode,MobileNo,EmailId,MajorActivity,MajorActivityName,EnterpriseType,EnterpriseTypee,CommmenceDate,PreviousEMType,PreviousEMNumber,TotalEmp,InvestmentCost
		  ,DicName,AppliedDate,ZedId,LastestCertification)

	SELECT top 1 MsmeId,ApplicationId,UdyogAadharNo,OwnerName,EnterpriseName,OrganisationType,OrganisationTypeName,SocialCategory,SocialCategoryName,Gender,PH,PanNo,Address,StateId,StateName,DistrictId
		  ,DistrictName,LgDistrictCode,Pincode,MobileNo,EmailId,MajorActivity,MajorActivityName,EnterpriseType,EnterpriseTypee,CommmenceDate,PreviousEMType,PreviousEMNumber,TotalEmp,InvestmentCost
		  ,DicName,AppliedDate,ZedId,LastestCertification FROM MsmeBasicInformationDeletedRecords where ZedId=@ZedId

		  
	SET IDENTITY_INSERT MsmeCertifications ON;
	INSERT INTO MsmeCertifications(
		   Id,ZedId,Certification,AuditsConducted,DomesticCustomers,InternationalCustomers,RawMaterialImported,OutsourcedProcesses,EnergySources,EvidenceSubmissionDate,CertificationBodyUserId
		  ,AcceptOrRejectDate,ReasonForRejection,DesktopAssessorId,SiteAssessorId,CoAssessorId,ModeOfAssessment,AssessmentDate,DesktopAccepted,DesktopAcceptOrRejectDate,DesktopReasonForRejection
		  ,NcCount,CertificationStatus,CertificationStatusDate,DaCertificateNo,SaCertificateNo,AssessorRemarks,NcStatus,Nc1Status,Nc2Status,Nc3Status,Nc4Status,Nc5Status,SaAssessorRemarks
		  ,IsSaVerified,IsSaSelfieSubmitted,SaAuditsConducted,SaDomesticCustomers,SaInternationalCustomers,SaRawMaterialImported,SaOutsourcedProcesses,SaEnergySources,CreatedDate,JoinRoomStatus
		  ,QrCodeSeqNo,NcFinalClosureDt)

	SELECT top 1 Id,ZedId,Certification,AuditsConducted,DomesticCustomers,InternationalCustomers,RawMaterialImported,OutsourcedProcesses,EnergySources,EvidenceSubmissionDate,CertificationBodyUserId
		  ,AcceptOrRejectDate,ReasonForRejection,DesktopAssessorId,SiteAssessorId,CoAssessorId,ModeOfAssessment,AssessmentDate,DesktopAccepted,DesktopAcceptOrRejectDate,DesktopReasonForRejection
		  ,NcCount,CertificationStatus,CertificationStatusDate,DaCertificateNo,SaCertificateNo,AssessorRemarks,NcStatus,Nc1Status,Nc2Status,Nc3Status,Nc4Status,Nc5Status,SaAssessorRemarks
		  ,IsSaVerified,IsSaSelfieSubmitted,SaAuditsConducted,SaDomesticCustomers,SaInternationalCustomers,SaRawMaterialImported,SaOutsourcedProcesses,SaEnergySources,CreatedDate,JoinRoomStatus
		  ,QrCodeSeqNo,NcFinalClosureDt FROM MsmeCertificationsDeletedRecords where ZedId=@ZedId
	SET IDENTITY_INSERT MsmeCertifications OFF;

		 UPDATE Users SET IsActive=1 where UserId=@ZedId


END
GO
