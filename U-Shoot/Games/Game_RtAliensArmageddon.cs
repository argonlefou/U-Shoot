using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UsCore.Config;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using static U_Shoot.Games.Game_WndHod3pc;

namespace U_Shoot.Games
{
    public class Game_RtAliensArmageddon : BaseGame32
    {
        //Both binaries only differ on the hardcoded resolution (1360x768 for original, 1920x1080 for the other one)
        private const string AA_930_DESC_ORI = "Aliens Armageddon - 09.30 US [Original Dump]";
        private const string AA_930_DESC_FHD = "Aliens Armageddon - 09.30 US [1920p mod]";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x08088211;

        private InjectionStruct32 _P1_NoCrosshair_InjectionStruct = new InjectionStruct32(0x0807109C, 6);
        private InjectionStruct32 _P2_NoCrosshair_InjectionStruct = new InjectionStruct32(0x0807111A, 6);
        #endregion

        #region INPUTS MEMORY ADDRESSES    

        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _P1_Struct_Address = 0x08DAB920;
        private UInt32 _P2_Struct_Address = 0x08DABAF0;
        //private UInt32 _Lamp_Address = 0x8ECEC5C;     //--> I/O board not correctly emulated with linuxloader, those Lamps memory region will not be written by the game
        private UInt32 _Lamp_Address = 0x08DABF40;      //--> Failsafe data for Lamps, but missing Gun buttons Lamps
        private InjectionStruct32 _Recoil_InjectionStruct = new InjectionStruct32(0x080883B5, 11);

        //Custom Data
        private UInt32 _RecoilStatus_CaveAddress;
        #endregion

        public Game_RtAliensArmageddon(GameConfig Config) : base(Config)
        {
            _KnownMd5Prints.Add(AA_930_DESC_ORI, "fe95d8a34331b95d14f788220e6b8fed");
            _KnownMd5Prints.Add(AA_930_DESC_FHD, "06b9d6d4d25d72fa3dc3ce1650becf4d");

            string ElfPath = _GameConfig.GetStringOption(ELFPATH_OPTION);

            _GameLauncher.Set_CmdLine_Args("-g \"" + Path.GetDirectoryName(ElfPath) + "\" " + _GameConfig.GetStringOption(LOADEROPTIONS_OPTION));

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
                if (buffer.SequenceEqual(new byte[] { 0x83, 0xEA, 0x01 }))
                {
                    Logger.WriteLog("Aliens Armageddon - 09.30 US" + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[AA_930_DESC_ORI];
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

        /// <summary>
        /// At that place, game acknoledged a gun0 or gun1 fired
        /// [ESP+4D] has a pointer to the struct containing the weapon's name, so it's possible to exclude flamethrower from custom recoil
        /// Names can be assault_rifle, shotgun, minigun, turret, fthrower, sniper, gunpod_2, launcher
        /// </summary>
        private void SetHack_Recoil()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov eax,[esp+000000D4]
            CaveMemory.Write_StrBytes("8B 84 24 D4 00 00 00");
            //add eax,04
            CaveMemory.Write_StrBytes("83 C0 04");
            //cmp [eax],72687466
            CaveMemory.Write_StrBytes("81 38 66 74 68 72"); //HEX equivalent of "fthr to exclude flamethrower (quicker than strcmp)
            //je originalcode
            CaveMemory.Write_StrBytes("74 07");
            //mov byte ptr [ebx+_RecoilStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 83");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //Originalcode:
            //mov [esp+04],edi
            CaveMemory.Write_StrBytes("89 7C 24 04");
            //mov [esp],00000000
            CaveMemory.Write_StrBytes("C7 04 24 00 00 00 00");

            //Inject it
            CaveMemory.InjectToAddress(_Recoil_InjectionStruct, "Recoil");
        }

        #endregion

        #region No Crosshair Hack

        /// <summary>
        /// To remove crosshair, we will change the cursor drawinf location to -1.0 to hide it.
        /// Small filtering added : looking at the player "playing" flag so that crosshair will still be visible on TEST menu
        /// </summary>
        protected override void Apply_NoCrosshairMemoryHack()
        {
            Apply_P1NoCrosshair_Hack();
            Apply_P2NoCrosshair_Hack();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Location is harcoded memory address, so reading it to ensure compatibility with a potential new future dump
        /// </summary>
        private void Apply_P1NoCrosshair_Hack()
        {
            UInt32 TargetAddress = ReadUInt32(_P1_NoCrosshair_InjectionStruct.InjectionOffset + 2);

            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //fstp dword ptr [TargetAddress]
            CaveMemory.Write_StrBytes("D9 1D");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(TargetAddress));
            //cmp byte ptr [_P1_Struct_Address + 1],01
            CaveMemory.Write_StrBytes("80 3D");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_P1_Struct_Address + 1));
            CaveMemory.Write_StrBytes("01");
            //jne exit
            CaveMemory.Write_StrBytes("75 0A");
            //mov [TargetAddress],BF800000
            CaveMemory.Write_StrBytes("C7 05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(TargetAddress));
            CaveMemory.Write_StrBytes("00 00 80 BF");

            //Inject it
            CaveMemory.InjectToAddress(_P1_NoCrosshair_InjectionStruct, "P1 NoCrosshair");
        }
        private void Apply_P2NoCrosshair_Hack()
        {
            UInt32 TargetAddress = ReadUInt32(_P2_NoCrosshair_InjectionStruct.InjectionOffset + 2);

            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            ///fstp dword ptr [TargetAddress]
            CaveMemory.Write_StrBytes("D9 1D");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(TargetAddress));
            //cmp byte ptr [_P2_Struct_Address + 1],01
            CaveMemory.Write_StrBytes("80 3D");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_P2_Struct_Address + 1));
            CaveMemory.Write_StrBytes("01");
            //jne exit
            CaveMemory.Write_StrBytes("75 0A");
            //mov [TargetAddress],BF800000
            CaveMemory.Write_StrBytes("C7 05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(TargetAddress));
            CaveMemory.Write_StrBytes("00 00 80 BF");

            //InjectIt
            CaveMemory.InjectToAddress(_P2_NoCrosshair_InjectionStruct, "P2 NoCrosshair");
        }
        #endregion

        #endregion

        #region Outputs

        /// <summary>
        /// Create the Output list that we will be looking for and forward to MameHooker
        /// </summary>
        protected override void CreateOutputList()
        {
            _Outputs = new List<GameOutput>()
            {
                new GameOutput(OutputId.P1_LmpStart),
                new GameOutput(OutputId.P1_LmpHolder),
                new GameOutput(OutputId.P1_LmpGun),
                new GameOutput(OutputId.P1_LmpGunGrenadeBtn),
                new GameOutput(OutputId.P1_LmpGunMolding),
                new GameOutput(OutputId.P2_LmpHolder),
                new GameOutput(OutputId.P2_LmpStart),
                new GameOutput(OutputId.P2_LmpGun),
                new GameOutput(OutputId.P2_LmpGunGrenadeBtn),
                new GameOutput(OutputId.P2_LmpGunMolding),
                new GameOutput(OutputId.LmpSpeaker),
                new GameOutput(OutputId.LmpMarqueeBacklight),
                new GameOutput(OutputId.LmpMarqueeUplight),
                new GameOutput(OutputId.LmpUpperCtrlPanel),
                new GameOutput(OutputId.LmpLowerCtrlPanel),
                new GameOutput(OutputId.LmpBillboard),
                new GameOutput(OutputId.P1_GunMotor),
                new GameOutput(OutputId.P2_GunMotor),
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
            SetOutputValue(OutputId.P1_LmpStart, (int)(ReadFloat(_Lamp_Address) * 200.0));
            SetOutputValue(OutputId.P1_LmpHolder, (int)(ReadFloat(_Lamp_Address + 0x18) * 200.0));
        //    SetOutputValue(OutputId.P1_LmpGun, ReadByte(_Lamp_Address));
        //    SetOutputValue(OutputId.P1_LmpGunGrenadeBtn, ReadByte(_Lamp_Address + 0x10));
            SetOutputValue(OutputId.P1_LmpGunMolding, (int)(ReadFloat(_Lamp_Address + 0x24) * 200.0));

            SetOutputValue(OutputId.P2_LmpStart, (int)(ReadFloat(_Lamp_Address + 0x04) * 200.0));
            SetOutputValue(OutputId.P2_LmpHolder, (int)(ReadFloat(_Lamp_Address + 0x1C) * 200.0));
        //    SetOutputValue(OutputId.P2_LmpGun, ReadByte(_Lamp_Address + 0x0C));
        //    SetOutputValue(OutputId.P2_LmpGunGrenadeBtn, ReadByte(_Lamp_Address + 0x14));
            SetOutputValue(OutputId.P2_LmpGunMolding, (int)(ReadFloat(_Lamp_Address + 0x28) * 200.0));

            SetOutputValue(OutputId.LmpSpeaker, (int)(ReadFloat(_Lamp_Address + 0x2C) * 200.0));
            SetOutputValue(OutputId.LmpBillboard, (int)(ReadFloat(_Lamp_Address + 0x14) * 200.0));
            SetOutputValue(OutputId.LmpMarqueeBacklight, (int)(ReadFloat(_Lamp_Address + 0x10) * 200.0));
            SetOutputValue(OutputId.LmpMarqueeUplight, (int)(ReadFloat(_Lamp_Address + 0x20) * 200.0));
            SetOutputValue(OutputId.LmpUpperCtrlPanel, (int)(ReadFloat(_Lamp_Address + 0x08) * 200.0));
            SetOutputValue(OutputId.LmpLowerCtrlPanel, (int)(ReadFloat(_Lamp_Address + 0x0C) * 200.0));

            //Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;
                int GrenadeLamp = 0;

                //Check if the Player is currently playing
                UInt32 PlayerStruct_Address = _P1_Struct_Address + (0x1D0 * i);
                if (ReadByte(PlayerStruct_Address + 0x01) == 1)
                {
                    _Ammo[i] = ReadInt32(PlayerStruct_Address + 0x68);
                    if (_Ammo[i] < 0)
                        _Ammo[i] = 0;

                    _Life[i] = ReadInt32(PlayerStruct_Address + 0x10);
                    if (_Life[i] < 0)
                        _Life[i] = 0;

                    //[Damaged] custom Output                
                    if (_Life[i] < _LastLife[i])
                        SetOutputValue(OutputId.P1_Damaged + i, 1);

                    //Custom recoil by reading and resetting FLAG
                    if (ReadByte(_RecoilStatus_CaveAddress + i) == 1)
                    {
                        SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                        WriteByte(_RecoilStatus_CaveAddress + i, 0);
                    }

                    //Reconstructiong the Grenade Button Lamp based on the Ammo count
                    int GrenadeCount = ReadInt32(PlayerStruct_Address + 0xA4);
                    if (GrenadeCount > 0)
                        GrenadeLamp = 1;
                }

                _LastLife[i] = _Life[i];
                _LastAmmo[i] = _Ammo[i];               

                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
                SetOutputValue(OutputId.P1_Life + i, _Life[i]);
                SetOutputValue(OutputId.P1_LmpGunGrenadeBtn + i, GrenadeLamp);
            }

            //SetOutputValue(OutputId.Credits, ReadByte(_Credits_Address));
        }

        #endregion
    }
}
