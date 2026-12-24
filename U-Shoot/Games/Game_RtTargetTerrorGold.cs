using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UsCore.Config;
using UsCore.Logging;
using UsCore.MameOutput;
using UsCore.Memory;
using UsCore.VirtualControllers;

namespace U_Shoot.Games
{
    public class Game_RtTargetTerrorGold : BaseGame32
    {
        protected override bool PATCH_PEB_DEBUG_FLAG { get { return false; } }

        //Both binaries only differ at one UInt32 value (at 0x85AE0E4)
        private const string TTG_212_DESC = "Target Terror Gold - FORCE REV 2.12LIN";

        private const string ELFPATH_OPTION = "Game ELF [game]";
        private const string LOADEROPTIONS_OPTION = "LinuxLoader options";
        private const string WHITEFLASH_OPTION = "No white flash";

        #region LOADER MEMORY ADDRESSES                
        //Check instruction for game loaded
        private UInt32 _GameLoaded_Check_Address = 0x080C73CB;

        private UInt32 _NoFlash_Patch_Address = 0x80C82AC;
        private NopStruct32 _Nop_ShotDelay1 = new NopStruct32(0x08060C1A, 6);
        private NopStruct32 _Nop_ShotDelay2 = new NopStruct32(0x08060BB4, 6);
        #endregion

        #region INPUTS MEMORY ADDRESSES    
        private NopStruct32 _Nop_CalibrationX = new NopStruct32(0x080615C4,3);
        private NopStruct32 _Nop_CalibrationY = new NopStruct32(0x080615D0, 3);
        private InjectionStruct32 _Inputs_Injectionstruct = new InjectionStruct32(0x806176B, 5);

        //Custom Data
        private UInt32 _SerialMsgToProcess_CaveAddress;
        private UInt32 _SerialMsgNewDataFlags_CaveAddress;
        private UInt32 _SerialMsgLength_CaveAddress;
        private UInt32 _SerialMsgBufferPtr_CaveAddress;
        private UInt32 _Buttons_CaveAddress;
        private UInt32 _Axes_CaveAddress;
        #endregion

        #region OUTPUTS MEMORY ADDRESSES
        private UInt32 _gPlayers_Address = 0x081DDF00;
        private UInt32 _Player_State_Offset = 0x18;
        private UInt32 _Player_Life_Offset = 0x30;
        private UInt32 _Player_Weapon_Offset = 0x34;
        private UInt32 _Player_Ammo_Offset = 0x3A;
        private UInt32 _GS_PLAYING_minigame_loaded_Address = 0x8134AD8;
        //private UInt32 _CoinsNumber_Address = 0x081DFCE5;
        //private UInt32 _CoinValue_Address = 0x081DC304;
        private InjectionStruct32 _MiniGameRecoil_InjectionStruct = new InjectionStruct32(0x080628D7, 5);

        //Custom Data
        private UInt32 _RecoilStatus_CaveAddress = 0;
        #endregion        

        private int[] _LastWeapon;

        public Game_RtTargetTerrorGold(GameConfig Config) : base(Config)
        {
            _LastWeapon = new int[_GameConfig.PlayerCount];

            _KnownMd5Prints.Add(TTG_212_DESC, "ff96481d27c47424bd7759f0213faf8f");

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
                if (buffer.SequenceEqual(new byte[] { 0xC7, 0x05, 0xE5 }))
                {
                    Logger.WriteLog(TTG_212_DESC + " binary detected");
                    _TargetProcess_Md5Hash = _KnownMd5Prints[TTG_212_DESC];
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

        #region Screen

        /// <summary>
        /// Convert client area pointer location to Game speciffic data for memory injection
        /// </summary>
        public override bool GameScale(VirtualPlayerController PlayerController)
        {
            if (_Process_Handle != IntPtr.Zero)
            {
                try
                {
                    double TotalResX = _ClientRect.Right - _ClientRect.Left;
                    double TotalResY = _ClientRect.Bottom - _ClientRect.Top;
                    Logger.WriteLog(" > Game Window Rect (Px) = [ " + TotalResX + "x" + TotalResY + " ]");

                    double dMinX = 0;
                    double dMinY = 0;
                    double dMaxX = 639.0;
                    double dMaxY = 479.0;
                    double dRangeX = dMaxX - dMinX + 1;
                    double dRangeY = dMaxY - dMinY + 1;

                    PlayerController.Computed_X = Convert.ToInt32(Math.Round(dRangeX * PlayerController.Computed_X / TotalResX));
                    PlayerController.Computed_Y = Convert.ToInt32(Math.Round(dRangeY * PlayerController.Computed_Y / TotalResY));
                    if (PlayerController.Computed_X < (int)dMinX)
                        PlayerController.Computed_X = (int)dMinX;
                    if (PlayerController.Computed_Y < (int)dMinY)
                        PlayerController.Computed_Y = (int)dMinY;
                    if (PlayerController.Computed_X > (int)dMaxX)
                        PlayerController.Computed_X = (int)dMaxX;
                    if (PlayerController.Computed_Y > (int)dMaxY)
                        PlayerController.Computed_Y = (int)dMaxY;

                    return true;
                }
                catch (Exception ex)
                {
                    Logger.WriteLog("Error scaling mouse coordonates to GameFormat : " + ex.Message.ToString());
                }
            }
            return false;
        }

        #endregion

        #region MemoryHack

        protected override void Apply_MemoryHacks()
        {
            base.Apply_MemoryHacks();
            RaiseGameHookedEvent();
        }

        #region Loader Hack

        protected override void Apply_LoaderMemoryHack()
        {
            //JMP over the white flash drawing procedure
            if (_GameConfig.GetBoolOption(WHITEFLASH_OPTION))
                WriteByte(_NoFlash_Patch_Address, 0xEB);

            //Game is waiting a bit between the white flash drawing and the lightgun message handling (to be sure the lightgun got the flash correctly ?)
            //Removing the wait to have a instant shot when pressing the trigger
            SetNops(GameProcess_ModuleBaseAddress, _Nop_ShotDelay1);
            SetNops(GameProcess_ModuleBaseAddress, _Nop_ShotDelay2);

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        #endregion

        #region Inputs Hack

        protected override void Apply_InputsMemoryHack()
        {
            Create_InputsDataBank();
            _SerialMsgToProcess_CaveAddress = InputsDatabank_Address;
            _SerialMsgNewDataFlags_CaveAddress = InputsDatabank_Address + 4;
            _SerialMsgLength_CaveAddress = InputsDatabank_Address + 0x10;
            _SerialMsgBufferPtr_CaveAddress = InputsDatabank_Address + 0x20;

            _Axes_CaveAddress = InputsDatabank_Address + 0x30;
            _Buttons_CaveAddress = InputsDatabank_Address + 0x70;            

            WriteBytes(_SerialMsgLength_CaveAddress, BitConverter.GetBytes(15));
            WriteBytes(_SerialMsgLength_CaveAddress + 4, BitConverter.GetBytes(15));
            WriteBytes(_SerialMsgLength_CaveAddress + 8, BitConverter.GetBytes(19));

            WriteBytes(_SerialMsgBufferPtr_CaveAddress, BitConverter.GetBytes(_Axes_CaveAddress));
            WriteBytes(_SerialMsgBufferPtr_CaveAddress + 4, BitConverter.GetBytes(_Axes_CaveAddress + 0x20));
            WriteBytes(_SerialMsgBufferPtr_CaveAddress + 8, BitConverter.GetBytes(_Buttons_CaveAddress));

            //Axis Buffer Init
            WriteBytes(_Axes_CaveAddress, new byte[] { 0x0E, 0x67, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x00 });
            WriteBytes(_Axes_CaveAddress + 0x20, new byte[] { 0x0E, 0x47, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x00 });
            //Button Buffer Init
            WriteBytes(_Buttons_CaveAddress, new byte[] { 0x12, 0x53, 0x30, 0x30, 0x31, 0x31, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x30, 0x00 });

            SetHack_Inputs();

            //Disabling the calibration calculation so that given data from U-Shoot is already accurate
            SetNops(0, _Nop_CalibrationX);
            SetNops(0, _Nop_CalibrationY);

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// Game is calling a function to get Serial messages, as long as they come in a loop
        /// Changing a bit the way it work to poll each frame for the 3 different messages :
        /// - Button input
        /// - gun 1 input
        /// - gun 2 input
        /// Each message is parsed after beeing received, it's not possible to send all 3 in one batch
        /// </summary>
        private void SetHack_Inputs()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //movzx eax,byte ptr [_SerialMsgToProcess_CaveAddress]
            CaveMemory.Write_StrBytes("0F B6 05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgToProcess_CaveAddress));
            //dec eax
            CaveMemory.Write_StrBytes("48");
            //cmp eax, FFFFFFFF
            CaveMemory.Write_StrBytes("3D FF FF FF FF");
            //jne NotFinished
            CaveMemory.Write_StrBytes("75 0E");
            //mov [_SerialMsgToProcess_CaveAddress],03
            CaveMemory.Write_StrBytes("C6 05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgToProcess_CaveAddress));
            CaveMemory.Write_StrBytes("03");
            //mov eax,00000001
            CaveMemory.Write_StrBytes("B8 01 00 00 00");
            //jmp exit
            CaveMemory.Write_StrBytes("EB 30");

            //Notfinished:
            //mov [_SerialMsgToProcess_CaveAddress],eax
            CaveMemory.Write_StrBytes("89 05");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgToProcess_CaveAddress));
            //cmp byte ptr [eax+_SerialMsgNewDataFlags_CaveAddress],01
            CaveMemory.Write_StrBytes("80 B8");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgNewDataFlags_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //jne NoNewData
            CaveMemory.Write_StrBytes("75 DB");
            //push esi
            CaveMemory.Write_StrBytes("56");
            //push edi
            CaveMemory.Write_StrBytes("57");
            //push ecx
            CaveMemory.Write_StrBytes("51");
            //mov edi,esi
            CaveMemory.Write_StrBytes("8B FE");
            //mov esi,[eax*4+_SerialMsgBufferPtr_CaveAddress]
            CaveMemory.Write_StrBytes("8B 34 85");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgBufferPtr_CaveAddress));
            //mov ecx,[eax*4+_SerialMsgLength_CaveAddress]
            CaveMemory.Write_StrBytes("8B 0C 85");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgLength_CaveAddress));
            //repe movsb
            CaveMemory.Write_StrBytes("F3 A4");
            //pop ecx
            CaveMemory.Write_StrBytes("59");
            //pop edi
            CaveMemory.Write_StrBytes("5F");
            //pop esi
            CaveMemory.Write_StrBytes("5E");
            //mov byte ptr[eax+12345674],00
            CaveMemory.Write_StrBytes("C6 80");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_SerialMsgNewDataFlags_CaveAddress));
            CaveMemory.Write_StrBytes("00");
            //xor eax,eax
            CaveMemory.Write_StrBytes("31 C0");

            //Exit:
            //Inject it
            CaveMemory.InjectToAddress(_Inputs_Injectionstruct, "Inputs");
        }

        #endregion

        #region Outputs Hack

        protected override void Apply_OutputsMemoryHack()
        {
            Create_OutputsDataBank();
            _RecoilStatus_CaveAddress = OutputsDatabank_Address;

            SetHack_MiniGameRecoil();

            Logger.WriteLog(MethodBase.GetCurrentMethod().Name + "() complete");
        }

        /// <summary>
        /// There a a few different minigames, and usual weapon/ammo stuf can't be unsed in them
        /// On top of that, each one of them has it's own structure, script and way of handling Trigger
        /// Most common point is the call to FBShot_Add(), we can intercept the call and use that Flag later 
        /// </summary>
        private void SetHack_MiniGameRecoil()
        {
            Codecave32 CaveMemory = new Codecave32(_Process, GameProcess_ModuleBaseAddress);

            //mov ecx,[esp+08]
            CaveMemory.Write_StrBytes("8B 4C 24 08");
            //mov byte ptr [ecx+_RecoilStatus_CaveAddress],01
            CaveMemory.Write_StrBytes("C6 81");
            CaveMemory.Write_Bytes(BitConverter.GetBytes(_RecoilStatus_CaveAddress));
            CaveMemory.Write_StrBytes("01");
            //mov ecx,edx
            CaveMemory.Write_StrBytes("89 D1");
            //shl ecx,04
            CaveMemory.Write_StrBytes("C1 E1 04");

            //Inject it
            CaveMemory.InjectToAddress(_MiniGameRecoil_InjectionStruct, "Recoil");
        }

        #endregion

        #endregion

        #region Inputs

        protected override void GameController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("EXIT"))
            {
                Close();
            }
            else if (e.ButtonName.Equals("COIN 1"))
            {
                WriteByte(_Buttons_CaveAddress + 10, 0x31);
            }
            else if (e.ButtonName.Equals("COIN 2"))
            {
                WriteByte(_Buttons_CaveAddress + 11, 0x31);
            }
            else if (e.ButtonName.Equals("VOLUME UP"))
            {
                WriteByte(_Buttons_CaveAddress + 12, 0x31);
            }
            else if (e.ButtonName.Equals("VOLUME DOWN"))
            {
                WriteByte(_Buttons_CaveAddress + 13, 0x31);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                WriteByte(_Buttons_CaveAddress + 15, 0x31);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                WriteByte(_Buttons_CaveAddress + 14, 0x31);
            }
            else if (e.ButtonName.Equals("BILL VALIDATOR"))
            {
                WriteByte(_Buttons_CaveAddress + 17, 0x31);
            }

            //Setting flag to update the data with the codecave
            WriteByte(_SerialMsgNewDataFlags_CaveAddress + 2, 0x01);
        }

        protected override void GameController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.ButtonName.Equals("COIN 1"))
            {
                WriteByte(_Buttons_CaveAddress + 10, 0x30);
            }
            else if (e.ButtonName.Equals("COIN 2"))
            {
                WriteByte(_Buttons_CaveAddress + 11, 0x30);
            }
            else if (e.ButtonName.Equals("VOLUME UP"))
            {
                WriteByte(_Buttons_CaveAddress + 12, 0x30);
            }
            else if (e.ButtonName.Equals("VOLUME DOWN"))
            {
                WriteByte(_Buttons_CaveAddress + 13, 0x30);
            }
            else if (e.ButtonName.Equals("SERVICE"))
            {
                WriteByte(_Buttons_CaveAddress + 15, 0x30);
            }
            else if (e.ButtonName.Equals("TEST"))
            {
                WriteByte(_Buttons_CaveAddress + 14, 0x30);
            }
            else if (e.ButtonName.Equals("BILL VALIDATOR"))
            {
                WriteByte(_Buttons_CaveAddress + 17, 0x30);
            }

            //Setting flag to update the data with the codecave
            WriteByte(_SerialMsgNewDataFlags_CaveAddress + 2, 0x01);
        }

        protected override void UpdateAxis(PlayerID Id, int X, int Y)
        {
            if (Id != PlayerID.None)
            {
                string sX = ((UInt16)X).ToString("X4");
                string sY = ((UInt16)Y).ToString("X4");

                WriteBytes(_Axes_CaveAddress + 6 + (0x20 * (uint)Id), Encoding.ASCII.GetBytes(sY));
                WriteBytes(_Axes_CaveAddress + 10 + (0x20 * (uint)Id), Encoding.ASCII.GetBytes(sX));

                //Setting flag to update the data with the codecave
                WriteByte(_SerialMsgNewDataFlags_CaveAddress + (uint)Id, 0x01);
            }
        }

        protected override void PlayerController_OnButtonDown(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    WriteByte(_Buttons_CaveAddress + 4 + PlayerIndex, 0x30);

                    //Setting flag to update the AXIS as well when a trigger is detected
                    WriteByte(_SerialMsgNewDataFlags_CaveAddress + PlayerIndex, 0x01);
                }
                else if (e.ButtonName.Equals("RELOAD"))
                {
                    WriteByte(_Buttons_CaveAddress + 6 + PlayerIndex, 0x31);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    WriteByte(_Buttons_CaveAddress + 8 + PlayerIndex, 0x31);
                }

                //Setting flag to update the data with the codecave
                WriteByte(_SerialMsgNewDataFlags_CaveAddress + 2, 0x01);
            }
        }
        protected override void PlayerController_OnButtonUp(object sender, VirtualGameControler.ButtonDownEventArgs e)
        {
            if (e.Id != PlayerID.None)
            {
                UInt32 PlayerIndex = (UInt32)e.Id;

                if (e.ButtonName.Equals("TRIGGER"))
                {
                    WriteByte(_Buttons_CaveAddress + 4 + PlayerIndex, 0x31);
                }
                else if (e.ButtonName.Equals("RELOAD"))
                {
                    WriteByte(_Buttons_CaveAddress + 6 + PlayerIndex, 0x30);
                }
                else if (e.ButtonName.Equals("START"))
                {
                    WriteByte(_Buttons_CaveAddress + 8 + PlayerIndex, 0x30);
                }

                //Setting flag to update the data with the codecave
                WriteByte(_SerialMsgNewDataFlags_CaveAddress + 2, 0x01);
            }
        }

        #endregion

        #region Outputs

        /// <summary>
        /// Create the Output list that we will be looking for and forward to MameHooker
        /// </summary>
        protected override void CreateOutputList()
        {
            _Outputs = new List<GameOutput>()
            {
                new SyncBlinkingGameOutput(OutputId.P1_CtmLmpStart, 500),
                new SyncBlinkingGameOutput(OutputId.P2_CtmLmpStart, 500),
                new GameOutput(OutputId.P1_Ammo),
                new GameOutput(OutputId.P2_Ammo),
                new AsyncGameOutput(OutputId.P1_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new AsyncGameOutput(OutputId.P2_CtmRecoil, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_ON_DELAY), ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_RECOIL_OFF_DELAY), 0),
                new GameOutput(OutputId.P1_Life),
                new GameOutput(OutputId.P2_Life),
                new AsyncGameOutput(OutputId.P1_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0),
                new AsyncGameOutput(OutputId.P2_Damaged, ProgramConfig.GetInstance().GetNumericOption(ProgramConfig.OUTPUTS_DAMAGED_DELAY), 100, 0)
                //new GameOutput(OutputId.Credits),
            };
        }

        /// <summary>
        /// Update all Outputs values before sending them to MameHooker
        /// </summary>
        public override void UpdateOutputValues()
        {
            //Gamestate:
            // 02 = Title screen / Attract DEMO
            // 04 = Level Select
            // 05 = InGame
            // 08 = Game Over screen
            // 12 = Test Mode

            //Custom Outputs
            for (uint i = 0; i < _GameConfig.PlayerCount; i++)
            {
                _Life[i] = 0;
                _Ammo[i] = 0;

                //Check Player Status:
                //0 = Playing, dead
                //1 = Playing, alive
                //2 = Continue screen
                //3 = Title/Attract
                UInt32 Player_Address = _gPlayers_Address + (0x558 * i);
                if (ReadByte(Player_Address + _Player_State_Offset) == 1)
                {
                    //Force Start Lamp to Off
                    SetOutputValue(OutputId.P1_CtmLmpStart + i, 0);

                    //If a mini game is loaded, using the custom recoil flag
                    if (ReadByte(_GS_PLAYING_minigame_loaded_Address) == 01)
                    {
                        if (ReadByte(_RecoilStatus_CaveAddress + i) == 1)
                        {
                            SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                            WriteByte(_RecoilStatus_CaveAddress + i, 0);
                        }
                    }
                    else
                    {
                        _Ammo[i] = ReadByte(Player_Address + _Player_Ammo_Offset);
                        if (_Ammo[i] < 0)
                            _Ammo[i] = 0;

                        _Life[i] = ReadByte(Player_Address + _Player_Life_Offset);
                        if (_Life[i] < 0)
                            _Life[i] = 0;

                        //To get recoil, we"ll check what kind of weapon is used and calculate accordingly
                        //Some weapons have standard recoil based on Ammo, other don't (Flame Thrower)
                        // 1 = Beretta
                        // 2 = Machinegun
                        // 3 = Shotgun
                        // 4 = Grenade Launcher
                        // 5 = RPP
                        // 6 = Flame Thrower
                        // 7 - Shocker
                        // 8 - FreezeGun

                        // - NOTE - Recoil in Hunt game (bonus game) is not activated here. Look at 0x080B4390 for ammo decrease (need to verify for P2, also)
                        //Maybe check game mode ???
                        int Weapon = ReadByte(Player_Address + _Player_Weapon_Offset);
                        if (Weapon != 6)
                        {
                            if (_LastWeapon[i] == Weapon)
                            {
                                if (_Ammo[i] < _LastAmmo[i])
                                    SetOutputValue(OutputId.P1_CtmRecoil + i, 1);
                            }
                        }
                        _LastWeapon[i] = Weapon;

                        //[Damaged] custom Output                
                        if (_Life[i] < _LastLife[i])
                            SetOutputValue(OutputId.P1_Damaged + i, 1);
                    }
                }
                else
                {
                    //Enable Start Lamp Blinking
                    SetOutputValue(OutputId.P1_CtmLmpStart + i, -1);
                }

                _LastLife[i] = _Life[i];
                _LastAmmo[i] = _Ammo[i];

                SetOutputValue(OutputId.P1_Ammo + i, _Ammo[i]);
                SetOutputValue(OutputId.P1_Life + i, _Life[i]);
            }

            // For Credits, we need to compute the coin number * coin value
            /*float fCoinValue = BitConverter.ToSingle(ReadBytes(_CoinValue_Address, 4), 0);
            UInt32 fCoinNumber = BitConverter.ToUInt32(ReadBytes(_CoinsNumber_Address, 4), 0);
            float fCredits = fCoinValue * (float)fCoinNumber;
            SetOutputValue(OutputId.Credits, (int)fCredits);*/
        }

        #endregion
    }
}
