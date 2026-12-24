using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UsCore.Config;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;

namespace U_Shoot.Games
{
    public class Game_RtTerminator : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        //Both binaries only differ at one UInt32 value (at 0x85AE0E4)
        private const string TS_125_DESC_OLD = "Terminator Salvation - 01.25 US [Old Dump]";
        private const string TS_125_DESC_NEW = "Terminator Salvation - 01.25 US [New Dump]";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x0811F6A0;
        #endregion

        #region INPUTS MEMORY ADDRESSES    

        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _Ammo_Address = 0x88DBF68;
        private UInt32 _WeaponNumber_Address = 0x88A5F80;
        private UInt32 _Lamp_Address = 0x88AE748;
        private UInt32 _GameState_Address = 0x088CD028;
        private UInt32 _PlayerStruct_Address = 0x088CC240;
        private InjectionStruct32 _Recoil_InjectionStruct = new InjectionStruct32(0x0811FCF2, 10);

        //Custom Data
        private UInt32 _RecoilStatus_CaveAddress = 0;
        #endregion

        private int[] _LastWeapon;

        public Game_RtTerminator(GameConfig Config) : base(Config)
        {
            _LastWeapon = new int[_GameConfig.PlayerCount];

            _KnownMd5Prints.Add(TS_125_DESC_OLD, "b1e68e0f4dc1db9ec04a1c0e83c9913e");
            _KnownMd5Prints.Add(TS_125_DESC_NEW, "bf3805b86ae465cd64f70ba34505a4c6");

            string GamePath = Path.GetDirectoryName(_GameConfig.GetStringOption(ELFPATH_OPTION));
            _GameLauncher.Set_CmdLine_Args("-g \"" + GamePath + "\" " + _GameConfig.GetStringOption(LOADEROPTIONS_OPTION));

            if (_GameConfig.HideConsole)
            {
                _GameLauncher.RedirectOutputsToNull = true;
                _GameLauncher.CreateNoWindow = true;
            }

            _GameLauncher.DisableDebugger = true;
        }

        protected override void ProcessTimerTick_Unhooked_CheckProc()
        {
            try
            {
                //To make sure LinuxLoader has loaded the rom entirely, we're looking for some random instruction to be present in memory before starting
                byte[] buffer = ReadBytes(_GameLoaded_Check_Address, 3);
                if (buffer.SequenceEqual(new byte[] { 0x83, 0x2C, 0xB5 }))
                {
                    Logger.WriteLog("Terminator Salvation - 01.25 US" + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[TS_125_DESC_NEW];
                }
                else
                {
                    Logger.WriteLog("Game not Loaded, waiting...");
                    return;
                }

                CheckMd5(_GameConfig.GetStringOption(ELFPATH_OPTION), _KnownMd5Prints);
                ReadGameDataFromMd5Hash(GAMEDATA_FOLDER);
                Apply_MemoryHacks();
            }
            catch (Exception Ex)
            {
                Logger.WriteLog("Error waiting for the game to be loaded : " + Ex.Message);
            }
        }

        protected override void Run_ProcessCreatedMd5Check()
        {
            //No need to check the linuxloader.exe program
            //Instead, ROM will be checked once loaded
        }

        #region MemoryHack

        protected override void Apply_MemoryHacks()
        {
            base.Apply_MemoryHacks();
            RaiseGameHookedEvent();
        }

        #region Loader Hack

        protected override void Apply_LoaderMemoryHack()
        {
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        #endregion

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _RecoilStatus_CaveAddress = OutputsDatabank_Address;

            SetHack_Recoil();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        //To get recoil, we cannot compute Ammo difference, because some weapons have infinite ammo
        //This game's procedure is called everytime a bullet is fire to choose what the game is going to do according to the current weapon.
        //Player index is in ESI
        private void SetHack_Recoil()
        {
            //Inserting codecave where a JA instruction is called (no choice)
            //Getting the jump address by reading the value to maintain compatibility with a potential different dump
            Int32 Ja_JumpOffset = ReadInt32(_Recoil_InjectionStruct.InjectionOffset + 6);

            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //push eax
            CaveMemory.Write_StrBytes("50");
            //mov byte ptr[esi+_RecoilStatus_CaveAddress], 1
            CaveMemory.Write_StrBytes("C6 86");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //cmp dword ptr[edi+10], 09
            CaveMemory.Write_StrBytes("83 7F 10 09");
            //ja 0811FF5E
            CaveMemory.Write_ja((UInt32)(_Recoil_InjectionStruct.InjectionOffset + 10 + Ja_JumpOffset));

            //Inject it
            CaveMemory.InjectToAddress(_Recoil_InjectionStruct, "Recoil");
        }

        #endregion

        #endregion

        #region Outputs

        /// <summary>
        /// Create the Output list that we will be looking for and forward to MameHooker
        /// </summary>
        protected override void CreateOutputList()
        {
            _Outputs = new List<GameOutput>
            {
                new GameOutput(OutputId.P1_LmpStart),
                new GameOutput(OutputId.P1_LmpHolder),
                new GameOutput(OutputId.P1_LmpGun_B),
                new GameOutput(OutputId.P1_LmpGunGrenadeBtn),
                new GameOutput(OutputId.P1_LmpGun),
                new GameOutput(OutputId.P2_LmpHolder),
                new GameOutput(OutputId.P2_LmpStart),
                new GameOutput(OutputId.P2_LmpGun_B),
                new GameOutput(OutputId.P2_LmpGunGrenadeBtn),
                new GameOutput(OutputId.P2_LmpGun),
                new GameOutput(OutputId.LmpBillboard),
                //new GameOutput(OutputId.P1_GunMotor),
                //new GameOutput(OutputId.P2_GunMotor),
                new GameOutput(OutputId.P1_Ammo),
                new GameOutput(OutputId.P2_Ammo),
                new AsyncGameOutput(OutputId.P1_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new AsyncGameOutput(OutputId.P2_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new GameOutput(OutputId.P1_Life),
                new GameOutput(OutputId.P2_Life),
                new AsyncGameOutput(OutputId.P1_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0),
                new AsyncGameOutput(OutputId.P2_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0)
            };
        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Original Outputs
            SetOutputValue(OutputId.P1_LmpStart, ReadByte(_Lamp_Address + 0x20) & 0x01);
            SetOutputValue(OutputId.P1_LmpHolder, ReadByte(_Lamp_Address + 0x08) & 0x01);
            SetOutputValue(OutputId.P1_LmpGun_B, ReadByte(_Lamp_Address + 0x60) & 0x01);
            SetOutputValue(OutputId.P1_LmpGunGrenadeBtn, ReadByte(_Lamp_Address + 0x70) & 0x01);
            SetOutputValue(OutputId.P1_LmpGun, ReadByte(_Lamp_Address + 0x68) & 0x01);
            SetOutputValue(OutputId.P2_LmpStart, ReadByte(_Lamp_Address + 0x30) & 0x01);
            SetOutputValue(OutputId.P2_LmpHolder, ReadByte(_Lamp_Address + 0x10) & 0x01);
            SetOutputValue(OutputId.P2_LmpGun_B, ReadByte(_Lamp_Address + 0x48) & 0x01);
            SetOutputValue(OutputId.P2_LmpGunGrenadeBtn, ReadByte(_Lamp_Address + 0x58) & 0x01);
            SetOutputValue(OutputId.P2_LmpGun, ReadByte(_Lamp_Address + 0x50) & 0x01);
            SetOutputValue(OutputId.LmpBillboard, ReadByte(_Lamp_Address) & 0x01);

            //Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;

                //Check GameState : 
                //2 = Intro
                //4 = Title
                //3 = Chapter Select
                //1 = Play
                int GameState = ReadInt32(_GameState_Address);
                if (GameState == 1)
                {
                    //Check Player Status:
                    //0 = Not Playing
                    //3 = Playing
                    int Player_Status = ReadInt32(_PlayerStruct_Address + (124 * i));
                    if (Player_Status == 3)
                    {
                        _Ammo[i] = ReadInt32(_Ammo_Address + (20 * i));
                        if (_Ammo[i] < 0)
                            _Ammo[i] = 0;

                        _Life[i] = ReadInt32(_PlayerStruct_Address + (124 * i) + 0x58);
                        if (_Life[i] < 0)
                            _Life[i] = 0;

                        //To get recoil, we can't use original mechanism as Teknoparrot is not emulating the gun board
                        //and the game is not doing the outputs
                        //Getting custom recoil by checking ammunition has one drawback this infinite ammo weapons
                        //Se we"ll check what kind of weapon is used and calculate accordingly
                        int Weapon = ReadInt32(_WeaponNumber_Address + (96 * i));

                        //For infinite ammo weapon, using memory hack to get data                   
                        if (Weapon == 5 || Weapon == 8 || Weapon == 9)
                        {
                            if (ReadByte(_RecoilStatus_CaveAddress + i) == 1)
                            {
                                SetOutputValue(OutputId.P1_CtmRecoil, 1);
                                WriteByte(_RecoilStatus_CaveAddress + i, 0);
                            }
                        }

                        //For other weapon, just check difference between ammo, and make sure that this smaller value is not due to a gun change
                        //0 = Shotgun
                        //1 = Regular gun
                        //2 = Gaitlin
                        //3-4 Grenade ?
                        else
                        {
                            if (_LastWeapon[i] == Weapon)
                            {
                                if (_Ammo[i] < _LastAmmo[i])
                                    SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                            }
                        }

                        //[Damaged] custom Output                
                        if (_Life[i] < _LastLife[i])
                            SetOutputValue(OutputId.P1_Damaged + i, 1);

                        _LastWeapon[i] = Weapon;
                    }
                }

                _LastLife[i] = _Life[i];
                _LastAmmo[i] = _Ammo[i];                

                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
                SetOutputValue(OutputId.P1_Life + i, _Life[i]);
            }
            
            //SetOutputValue(OutputId.Credits, ReadByte(_Credits_Address));
        }

        #endregion
    }
}
