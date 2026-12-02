"""Build an interactive Telemetry v2 instrumented copy of Superfighters SWF.

Never modifies reference/superfighters.swf or decompiled/.
Outputs a playable SWF to tools/oracle/telemetry_superfighters.swf that bypasses
the offline sitelock/ID.NET loader while preserving normal menus, audio, HUD,
and human/bot behavior, emitting structured REC|... trace lines for Ruffle capture
and rendering a compact on-screen T:<tick> watermark for zero-drift video sync.
"""

from __future__ import annotations

import argparse
import os
import re
import subprocess
import sys

REPO_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FFDEC = os.path.join(REPO_ROOT, "tools", "ffdec", "ffdec-cli.exe")
BASE_SWF = os.path.join(REPO_ROOT, "reference", "superfighters.swf")
OUT_SWF = os.path.join(REPO_ROOT, "tools", "oracle", "telemetry_superfighters.swf")
SCRIPTS_DIR = os.path.join(REPO_ROOT, "decompiled", "scripts", "scripts")
TEMP_DIR = os.path.join(REPO_ROOT, "tools", "oracle", "temp_telemetry")


def read_as(rel_path: str) -> str:
    full = os.path.join(SCRIPTS_DIR, rel_path)
    with open(full, "r", encoding="utf-8") as f:
        return f.read()


def write_patched(filename: str, content: str) -> str:
    os.makedirs(TEMP_DIR, exist_ok=True)
    out = os.path.join(TEMP_DIR, filename)
    with open(out, "w", encoding="utf-8") as f:
        f.write(content)
    return out


def replace_once(src: str, needle: str, replacement: str, label: str) -> str:
    if needle not in src:
        raise RuntimeError(f"Patch anchor not found for {label}:\n{needle[:160]}")
    return src.replace(needle, replacement, 1)


def patch_main_timeline() -> str:
    src = read_as("Superfighters_y8_idnet_locked_fp12_fla/MainTimeline.as")

    src, n1 = re.subn(
        r"public function checkSiteLockValid\(param1:Array\)\s*:\s*Boolean\s*\{[\s\S]*?return true;\s*\}",
        "public function checkSiteLockValid(param1:Array) : Boolean { return true; }",
        src,
        count=1,
    )
    if n1 != 1:
        raise RuntimeError("Failed to patch checkSiteLockValid in MainTimeline.as")

    src, n2 = re.subn(
        r"public function onEnterFrame\(param1:\*\)\s*:\s*void\s*\{[\s\S]*?gotoAndStop\(6\);\s*\}\s*\}\s*\}",
        """public function onEnterFrame(param1:*) : void
      {
         if(!this.m_gameIsRunning && framesLoaded >= 6)
         {
            if(currentFrame != 6)
            {
               gotoAndStop(6);
               return;
            }
            this.m_gameIsRunning = true;
            this.m_lastFrame = currentFrame;
            if(IDI.idnetUpdates == null)
            {
               IDI.idnetUpdates = new Array();
            }
            trace("REC|GAME_INIT|frame=" + currentFrame + "|loaded=" + framesLoaded + "|schema=2");
            try
            {
               this._game = new Main(stage,this);
               trace("REC|GAME_READY|ok=1");
            }
            catch(e:*)
            {
               trace("REC|BOOT_ERR|" + e);
            }
         }
      }""",
        src,
        count=1,
    )
    if n2 != 1:
        raise RuntimeError("Failed to patch onEnterFrame in MainTimeline.as")

    src, n3 = re.subn(
        r"internal function frame1\(\)\s*:\s*\*[\s\S]*?this\.loaderInfo\.addEventListener\(ProgressEvent\.PROGRESS,this\.LoadingProgress\);\s*\}",
        """internal function frame1() : *
      {
         this.m_lastFrame = -1;
         this.m_gameIsRunning = false;
         this._game = null;
         addEventListener("enterFrame",this.onEnterFrame);
         trace("REC|SESSION_BOOT|swf=superfighters|schema=2|loaded=" + framesLoaded);
         stop();
      }""",
        src,
        count=1,
    )
    if n3 != 1:
        raise RuntimeError("Failed to patch frame1 in MainTimeline.as")

    return write_patched("MainTimeline.as", src)


def patch_game_main(bot_arena_default: bool) -> str:
    src = read_as("Code/Handler/GameMain.as")
    arena_flag = "true" if bot_arena_default else "false"

    src = replace_once(
        src,
        "   import flash.ui.*;",
        "   import flash.ui.*;\n   import flash.text.TextField;\n   import flash.text.TextFormat;\n   import flash.utils.getQualifiedClassName;\n   import flash.utils.getTimer;",
        "GameMain imports",
    )

    src = replace_once(
        src,
        "      public static var DEBUG_MODE:Boolean = false;",
        f"""      public static var DEBUG_MODE:Boolean = false;
      public static var REC_TICK:int = 0;
      public static var REC_GLOBAL_TICK:int = 0;
      public static var REC_LIVE:Boolean = false;
      public static var REC_LVL:int = -1;
      public static var REC_BOT_ARENA:Boolean = {arena_flag};
      public static var REC_BOOKMARK_FLASH:int = 0;
      private var _recHud:TextField = null;
      private var _recArenaRestartDelay:int = -1;
      private var _recStageHooked:Boolean = false;""",
        "GameMain static telemetry fields",
    )

    src = replace_once(
        src,
        '         this._Handler_Output.Trace("Main Game Initialized");',
        """         this._Handler_Output.Trace("Main Game Initialized");
         this._recEnsureStageHud();""",
        "GameMain constructor HUD init",
    )

    src = replace_once(
        src,
        "         this._prevGameData = gameData;",
        """         this._prevGameData = gameData;
         this._recEnsureStageHud();
         REC_TICK = 0;
         this._recArenaRestartDelay = -1;
         REC_LIVE = (!gameData.isMenuDemo) || REC_BOT_ARENA;
         REC_LVL = gameData.lvl;
         try
         {
            var _pCount:int = gameData.pSetupData != null ? gameData.pSetupData.totalPlayers : 0;
            trace("REC|MATCH_START|lvl=" + gameData.lvl + "|mode=" + gameData.gameMode + "|players=" + _pCount + "|demo=" + (gameData.isMenuDemo ? 1 : 0) + "|botArena=" + (REC_BOT_ARENA ? 1 : 0) + "|gtick=" + REC_GLOBAL_TICK);
            trace("REC|MENU_STATE|" + REC_GLOBAL_TICK + "|" + (gameData.isMenuDemo ? "MENU_DEMO" : "MATCH_PLAY") + "|" + gameData.lvl + "|" + gameData.gameMode);
         }
         catch(e:*) {}""",
        "GameMain.StartNewGame hook",
    )

    src = replace_once(
        src,
        "         this._Handler_MenuMain.OpenMenu();",
        """         this._Handler_MenuMain.OpenMenu();
         try
         {
            trace("REC|MENU_STATE|" + REC_GLOBAL_TICK + "|OPEN_MENU|" + REC_LVL + "|0");
         }
         catch(e:*) {}""",
        "GameMain.BackToMainMenu hook",
    )

    src = replace_once(
        src,
        """         this._Handler_Sounds.Update(this._Handler_Slowmo.Slowmotion);""",
        """         this._Handler_Sounds.Update(this._Handler_Slowmo.Slowmotion);
         REC_TICK++;
         REC_GLOBAL_TICK++;
         this._recUpdateHud();
         if(REC_GLOBAL_TICK == 1 || REC_GLOBAL_TICK % 24 == 0)
         {
            try { trace("REC|SYNC|" + REC_TICK + "|" + REC_GLOBAL_TICK + "|" + getTimer() + "|" + REC_LVL); } catch(e:*) {}
         }
         if(REC_LIVE && (REC_TICK == 1 || REC_TICK % 4 == 0))
         {
            try
            {
               var _fullDump:Boolean = (REC_TICK == 1 || REC_TICK % 24 == 0);
               var _bList:Array = this.m_world.AllDynamicObjectList;
               var _parts:Array = [];
               var _bi:int = 0;
               var _maxBodies:int = _bList.length < 96 ? _bList.length : 96;
               while(_bi < _maxBodies)
               {
                  var _bd:b2Body = _bList[_bi];
                  if(_bd != null && _bd.m_userData != null && _bd.m_userData.destroyed != true)
                  {
                     var _od:* = _bd.m_userData.objectData;
                     var _vel:b2Vec2 = _bd.GetLinearVelocity();
                     var _isElev:Boolean = (_od != null && _od.IsElevator == true);
                     var _fireVal:int = (_od != null && _od.ObjectOnFire) ? 1 : 0;
                     var _moving:Boolean = (Math.abs(_vel.x) > 0.05 || Math.abs(_vel.y) > 0.05);
                     if(_fullDump || _moving || _fireVal == 1 || _isElev)
                     {
                        var _cls:String = getQualifiedClassName(_bd.m_userData);
                        var _pos:b2Vec2 = _bd.GetPosition();
                        var _hpVal:Number = _od != null ? _od.HP : -1;
                        var _dhbVal:int = (_od != null && _od.DrawHitBox) ? 1 : 0;
                        var _wVal:Number = (_od != null && _od.ShapeMC != null) ? _od.ShapeMC.width : 0;
                        var _hVal:Number = (_od != null && _od.ShapeMC != null) ? _od.ShapeMC.height : 0;
                        _parts.push(_bd.m_userData.IDNumber + ":" + _cls + ":" + (_pos.x * 30).toFixed(2) + ":" + (_pos.y * 30).toFixed(2) + ":" + _bd.GetAngle().toFixed(3) + ":" + _vel.x.toFixed(2) + ":" + _vel.y.toFixed(2) + ":" + _hpVal.toFixed(1) + ":" + _fireVal + ":" + _dhbVal + ":" + _wVal.toFixed(1) + ":" + _hVal.toFixed(1));
                     }
                  }
                  _bi++;
               }
               if(_parts.length > 0)
               {
                  trace("REC|BODIES|" + REC_TICK + "|" + _parts.join(";"));
               }
            }
            catch(e:*) {}
         }""",
        "GameMain.Update tick + adaptive body snapshot hook",
    )

    src = replace_once(
        src,
        "               this.ShowVictoryText();\n               this.ShowSpaceIndication();\n               this.ShowExternalLinks();",
        """               this.ShowVictoryText();
               this.ShowSpaceIndication();
               this.ShowExternalLinks();
               try
               {
                  trace("REC|MENU_STATE|" + REC_GLOBAL_TICK + "|ROUND_OVER|" + REC_LVL + "|" + this._Handler_Players.GetPlayerNrWinner());
               }
               catch(e:*) {}
               if(REC_BOT_ARENA)
               {
                  this._recArenaRestartDelay = 48;
               }""",
        "GameMain round-over BotArena hook",
    )

    src = replace_once(
        src,
        "         if(this._round_initialized > 0)",
        """         if(this._recArenaRestartDelay > 0)
         {
            --this._recArenaRestartDelay;
            if(this._recArenaRestartDelay == 0 && REC_BOT_ARENA && this._roundOver)
            {
               this._recArenaRestartDelay = -1;
               this.Restart();
               return;
            }
         }
         if(this._round_initialized > 0)""",
        "GameMain BotArena auto-restart countdown",
    )

    hud_methods = """
      private function _recEnsureStageHud() : void
      {
         try
         {
            if(this._stage == null) return;
            if(!this._recStageHooked)
            {
               this._recStageHooked = true;
               this._stage.addEventListener(KeyboardEvent.KEY_DOWN,this._recOnStageKeyDown,false,0,true);
            }
            if(this._recHud == null)
            {
               this._recHud = new TextField();
               this._recHud.mouseEnabled = false;
               this._recHud.selectable = false;
               this._recHud.background = true;
               this._recHud.backgroundColor = 0x0A0E14;
               this._recHud.border = true;
               this._recHud.borderColor = 0x00FF88;
               this._recHud.autoSize = "left";
               var _tf:TextFormat = new TextFormat("_typewriter",11,0x00FF88,true);
               this._recHud.defaultTextFormat = _tf;
               this._recHud.x = 4;
               this._recHud.y = 4;
               this._recHud.text = "T:00000 | BOOT";
               this._stage.addChild(this._recHud);
            }
         }
         catch(e:*) {}
      }

      private function _recOnStageKeyDown(e:KeyboardEvent) : void
      {
         try
         {
            if(e.keyCode == 120)
            {
               REC_BOOKMARK_FLASH = 36;
               var _isDemo:int = (this._prevGameData != null && this._prevGameData.isMenuDemo) ? 1 : 0;
               trace("REC|BOOKMARK|" + REC_TICK + "|" + REC_GLOBAL_TICK + "|" + REC_LVL + "|" + _isDemo);
            }
            else if(e.keyCode == 118)
            {
               REC_BOT_ARENA = !REC_BOT_ARENA;
               if(this._prevGameData != null)
               {
                  REC_LIVE = (!this._prevGameData.isMenuDemo) || REC_BOT_ARENA;
               }
               trace("REC|EVT|" + REC_TICK + "|BOT_ARENA_TOGGLE|" + (REC_BOT_ARENA ? 1 : 0) + "|" + REC_GLOBAL_TICK);
            }
         }
         catch(err:*) {}
      }

      private function _recUpdateHud() : void
      {
         try
         {
            if(this._recHud == null || this._stage == null) return;
            var _tStr:String = String(REC_TICK);
            while(_tStr.length < 5) _tStr = "0" + _tStr;
            var _modeTag:String = (this._prevGameData != null && this._prevGameData.isMenuDemo) ? "MENU" : "PLAY";
            var _sm:Number = this._Handler_Slowmo != null ? this._Handler_Slowmo.Slowmotion : 1.0;
            var _txt:String = "T:" + _tStr + " | G:" + REC_GLOBAL_TICK + " | L:" + REC_LVL + " | " + _modeTag + " | SM:" + _sm.toFixed(2);
            if(REC_BOT_ARENA) _txt += " | ARENA";
            if(REC_BOOKMARK_FLASH > 0)
            {
               REC_BOOKMARK_FLASH--;
               _txt += " | [F9 BOOKMARK]";
            }
            this._recHud.text = _txt;
            if(REC_GLOBAL_TICK % 24 == 1 && this._recHud.parent == this._stage)
            {
               this._stage.setChildIndex(this._recHud,this._stage.numChildren - 1);
            }
         }
         catch(e:*) {}
      }
"""

    last_brace = src.rfind("}")
    class_end = src.rfind("}", 0, last_brace)
    src = src[:class_end] + hud_methods + "\n" + src[class_end:]

    return write_patched("GameMain.as", src)


def patch_player_animation() -> str:
    src = read_as("Code/Data/Players/PlayerAnimation.as")

    getters = """
      public function get CurrentAnimationName() : String
      {
         return this._current_animation;
      }

      public function get HelpRotation() : Number
      {
         try
         {
            if(this._help_animation && this._this != null && this._this.ANIM != null && this._this.ANIM.HELPMC != null)
            {
               return this._this.ANIM.HELPMC.rotation;
            }
         }
         catch(e:*) {}
         return 0;
      }

      public function get DollRotation() : Number
      {
         try
         {
            if(this._this != null && this._this.ANIM != null && this._this.ANIM.DOLL != null)
            {
               return this._this.ANIM.DOLL.rotation;
            }
         }
         catch(e:*) {}
         return 0;
      }

      public function get WeaponFrame() : int
      {
         try
         {
            if(this._aim_animation && this._this != null && this._this.ANIM_WPN != null)
            {
               return this._this.ANIM_WPN.currentFrame;
            }
         }
         catch(e:*) {}
         return 0;
      }
"""

    src = replace_once(
        src,
        "      public function get CurrentFrame() : int",
        getters + "\n      public function get CurrentFrame() : int",
        "PlayerAnimation getters",
    )
    return write_patched("PlayerAnimation.as", src)


def patch_player() -> str:
    src = read_as("Code/Data/Players/Player.as")

    src = replace_once(
        src,
        "   import Code.Handler.Effects;",
        "   import Code.Handler.Effects;\n   import Code.Handler.GameMain;",
        "Player GameMain import",
    )

    # Record ALL players (both human and bots!) when REC_LIVE is active
    src = replace_once(
        src,
        """         this._PlayerAnimation.ProgressAnimation(this._game_speed);
         this._PlayerBars.Update(this.x,this.y,this._dynamic_mc.scaleX);""",
        """         this._PlayerAnimation.ProgressAnimation(this._game_speed);
         this._PlayerBars.Update(this.x,this.y,this._dynamic_mc.scaleX);
         if(GameMain.REC_LIVE)
         {
            this._recEmitPlayerTick();
         }""",
        "Player.Update tick hook",
    )

    # DIVE_START
    src = replace_once(
        src,
        '         this.DrainEnergy("SPRINT_DIVE");',
        """         this.DrainEnergy("SPRINT_DIVE");
         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|EVT|" + GameMain.REC_TICK + "|DIVE_START|" + this.PlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + this._PlayerState.AirVelocityY.toFixed(3) + "|" + this._PlayerState.DiveSpeed.toFixed(2) + "|" + (this._PlayerState.Sprinting ? 1 : 0) + "|" + (this._PlayerState.ShortDiveAvailable ? 1 : 0) + "|" + this._PlayerState.SprintEnergy.toFixed(1) + "|" + (this._bot ? 1 : 0));
            }
            catch(e:*) {}
         }""",
        "Player.Dive hook",
    )

    # ROLL_START
    src = replace_once(
        src,
        "         this._PlayerState.Rolling = true;",
        """         this._PlayerState.Rolling = true;
         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|EVT|" + GameMain.REC_TICK + "|ROLL_START|" + this.PlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + (this._PlayerState.Sprinting ? 1 : 0) + "|" + this._PlayerState.SprintEnergy.toFixed(1) + "|" + (this._bot ? 1 : 0));
            }
            catch(e:*) {}
         }""",
        "Player.Roll hook",
    )

    # DIVE_GRAB
    src = replace_once(
        src,
        "                                 this._players[this._PlayerState.GrabbedPlayerNr].GrabbedByOtherPlayer(true,this._PlayerState.LastDirX);",
        """                                 this._players[this._PlayerState.GrabbedPlayerNr].GrabbedByOtherPlayer(true,this._PlayerState.LastDirX);
                                 if(GameMain.REC_LIVE)
                                 {
                                    try
                                    {
                                       var _vg:* = this._players[this._PlayerState.GrabbedPlayerNr];
                                       trace("REC|EVT|" + GameMain.REC_TICK + "|DIVE_GRAB|" + this.PlayerNr + "|" + this._PlayerState.GrabbedPlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + _vg.PosX().toFixed(2) + "|" + _vg.PosY().toFixed(2) + "|" + this._PlayerAnimation.HelpRotation.toFixed(2));
                                    }
                                    catch(e:*) {}
                                 }""",
        "Player.DiveGrab hook",
    )

    # GRAB_DROP
    src = replace_once(
        src,
        "            this._players[this._PlayerState.GrabbedPlayerNr].GrabbedByOtherPlayer(false,this._PlayerState.LastDirX);",
        """            if(GameMain.REC_LIVE)
            {
               try
               {
                  trace("REC|EVT|" + GameMain.REC_TICK + "|GRAB_DROP|" + this.PlayerNr + "|" + this._PlayerState.GrabbedPlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerAnimation.HelpRotation.toFixed(2));
               }
               catch(e:*) {}
            }
            this._players[this._PlayerState.GrabbedPlayerNr].GrabbedByOtherPlayer(false,this._PlayerState.LastDirX);""",
        "Player.DropGrabbedPlayer hook",
    )

    # RANGED_DOWN
    src = replace_once(
        src,
        "                  this._PlayerState.DrawDelay = 1;\n               }\n            }\n         }\n         else\n         {\n            this._startAimASAP = true;\n         }\n      }\n      \n      private function RangedUp()",
        """                  this._PlayerState.DrawDelay = 1;
                  if(GameMain.REC_LIVE)
                  {
                     try
                     {
                        trace("REC|EVT|" + GameMain.REC_TICK + "|RANGED_DOWN|" + this.PlayerNr + "|" + this._PlayerState.CurrentAimAngle.toFixed(2) + "|" + this._PlayerState.CurrentRangeWeapon.Properties.WeaponType + "|" + this._PlayerState.CurrentRangeWeapon.Ammo + "|" + this._PlayerState.BackToIdleTimer + "|" + this._PlayerState.CurrentWeaponCooldown.toFixed(2));
                     }
                     catch(e:*) {}
                  }
               }
            }
         }
         else
         {
            this._startAimASAP = true;
         }
      }
      
      private function RangedUp()""",
        "Player.RangedDown hook",
    )

    # RANGED_UP
    src = replace_once(
        src,
        "               this._PlayerState.BackToIdleTimer = 6;\n               this.FireWeapon();\n            }\n         }\n      }\n      \n      private function ThrowDown()",
        """               this._PlayerState.BackToIdleTimer = 6;
               if(GameMain.REC_LIVE)
               {
                  try
                  {
                     var _ruWpn:String = this._PlayerState.CurrentRangeWeapon != null ? this._PlayerState.CurrentRangeWeapon.Properties.WeaponType : "-";
                     var _ruAmmo:int = this._PlayerState.CurrentRangeWeapon != null ? this._PlayerState.CurrentRangeWeapon.Ammo : 0;
                     trace("REC|EVT|" + GameMain.REC_TICK + "|RANGED_UP|" + this.PlayerNr + "|" + this._PlayerState.CurrentAimAngle.toFixed(2) + "|" + _ruWpn + "|" + _ruAmmo + "|" + this._PlayerState.BackToIdleTimer + "|" + this._PlayerState.DrawDelay.toFixed(2) + "|" + this._PlayerState.CurrentWeaponCooldown.toFixed(2));
                  }
                  catch(e:*) {}
               }
               this.FireWeapon();
            }
         }
      }
      
      private function ThrowDown()""",
        "Player.RangedUp hook",
    )

    # FIRE_WEAPON (includes live Flash ANIM_WPN & socket coordinates!)
    src = replace_once(
        src,
        "            this._PlayerState.CurrentFireFrame = 1;\n            this.ProgressAFS(true);",
        """            if(GameMain.REC_LIVE)
            {
               try
               {
                  var _awx:Number = (this._char != null && this._char.ANIM_WPN != null) ? this._char.ANIM_WPN.x : 0;
                  var _awy:Number = (this._char != null && this._char.ANIM_WPN != null) ? this._char.ANIM_WPN.y : 0;
                  var _fcx:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.FIRE_CENTER != null) ? this._char.ANIM_WPN.FIRE_CENTER.x : 0;
                  var _fcy:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.FIRE_CENTER != null) ? this._char.ANIM_WPN.FIRE_CENTER.y : 0;
                  var _lcx:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.LAZER_CENTER != null) ? this._char.ANIM_WPN.LAZER_CENTER.x : 0;
                  var _lcy:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.LAZER_CENTER != null) ? this._char.ANIM_WPN.LAZER_CENTER.y : 0;
                  var _acx:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.AIM_POSITION != null) ? this._char.ANIM_WPN.AIM_POSITION.x : 0;
                  var _acy:Number = (this._char != null && this._char.ANIM_WPN != null && this._char.ANIM_WPN.AIM_POSITION != null) ? this._char.ANIM_WPN.AIM_POSITION.y : 0;
                  trace("REC|EVT|" + GameMain.REC_TICK + "|FIRE_WEAPON|" + this.PlayerNr + "|" + this._PlayerState.CurrentRangeWeapon.Properties.WeaponType + "|" + this._PlayerState.CurrentAimAngle.toFixed(2) + "|" + this._PlayerState.CurrentRangeWeapon.Ammo + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.LastDirX + "|" + _awx.toFixed(2) + "," + _awy.toFixed(2) + "|" + _fcx.toFixed(2) + "," + _fcy.toFixed(2) + "|" + _lcx.toFixed(2) + "," + _lcy.toFixed(2) + "|" + _acx.toFixed(2) + "," + _acy.toFixed(2));
               }
               catch(e:*) {}
            }
            this._PlayerState.CurrentFireFrame = 1;
            this.ProgressAFS(true);""",
        "Player.FireWeapon socket hook",
    )

    # AIM_ABORT
    src = replace_once(
        src,
        "         this._PlayerState.Aiming = false;\n         this._startAimASAP = false;",
        """         if(GameMain.REC_LIVE && this._PlayerState.Aiming)
         {
            try
            {
               var _abWpn:String = this._PlayerState.CurrentRangeWeapon != null ? this._PlayerState.CurrentRangeWeapon.Properties.WeaponType : "-";
               trace("REC|EVT|" + GameMain.REC_TICK + "|AIM_ABORT|" + this.PlayerNr + "|" + (param1 ? 1 : 0) + "|" + this._PlayerState.CurrentAimAngle.toFixed(2) + "|" + _abWpn + "|" + this._PlayerState.BackToIdleTimer);
            }
            catch(e:*) {}
         }
         this._PlayerState.Aiming = false;
         this._startAimASAP = false;""",
        "Player.AbortAiming hook",
    )

    # KICK
    src = replace_once(
        src,
        "         _loc3_ = false;\n         _loc6_ = 0;\n         while(_loc6_ < this.m_world.DynamicObjectList.length)",
        """         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|EVT|" + GameMain.REC_TICK + "|KICK|" + this.PlayerNr + "|" + (param1 ? 1 : 0) + "|" + (param2 ? 1 : 0) + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + this._PlayerState.AirVelocityY.toFixed(3));
            }
            catch(e:*) {}
         }
         _loc3_ = false;
         _loc6_ = 0;
         while(_loc6_ < this.m_world.DynamicObjectList.length)""",
        "Player.Kick hook",
    )

    # WEAPON_PICKUP
    src = replace_once(
        src,
        "         if(_loc1_ != null)\n         {\n            if(_loc1_.GetUserData().isRanged == true)",
        """         if(_loc1_ != null)
         {
            if(GameMain.REC_LIVE)
            {
               try
               {
                  var _pw:* = _loc1_.GetUserData().weaponData;
                  var _pwt:String = (_pw != null && _pw.Properties != null) ? _pw.Properties.WeaponType : "ITEM";
                  var _pwa:int = _pw != null ? _pw.Ammo : 0;
                  trace("REC|EVT|" + GameMain.REC_TICK + "|WEAPON_PICKUP|" + this.PlayerNr + "|" + _pwt + "|" + _pwa + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2));
               }
               catch(e:*) {}
            }
            if(_loc1_.GetUserData().isRanged == true)""",
        "Player.GrabWeapon hook",
    )

    helper = """
      private function _recEmitPlayerTick() : void
      {
         try
         {
            var _km:int = 0;
            var _ki:int = 0;
            while(_ki < this._keyPressed.length && _ki < 12)
            {
               if(this._keyPressed[_ki])
               {
                  _km |= (1 << _ki);
               }
               _ki++;
            }
            var _fl:String = "";
            if(this._PlayerState.OnGround) _fl += "G";
            if(this._PlayerState.Jumping) _fl += "J";
            if(this._PlayerState.Falling) _fl += "F";
            if(this._PlayerState.Sprinting) _fl += "S";
            if(this._PlayerState.Kneeling) _fl += "K";
            if(this._PlayerState.Rolling) _fl += "R";
            if(this._PlayerState.Diving) _fl += "D";
            if(this._PlayerState.TakingCover) _fl += "C";
            if(this._PlayerState.Aiming) _fl += "A";
            if(this._PlayerState.Climbing) _fl += "L";
            if(this._PlayerState.Knockdowned) _fl += "N";
            if(this._PlayerState.Staggering) _fl += "T";
            if(this._PlayerState.GrabbedPlayer) _fl += "H";
            if(this._PlayerState.GrabbedByPlayer) _fl += "B";
            if(_fl == "") _fl = "-";

            var _wL:int = this.WalkCollision(-1,this._PlayerState.Jumping) ? 1 : 0;
            var _wR:int = this.WalkCollision(1,this._PlayerState.Jumping) ? 1 : 0;
            var _sL:int = this.CollisionSide(-1) ? 1 : 0;
            var _sR:int = this.CollisionSide(1) ? 1 : 0;
            var _probes:String = _wL + "," + _wR + "," + _sL + "," + _sR;

            var _rw:String = this._PlayerState.CurrentRangeWeapon != null ? this._PlayerState.CurrentRangeWeapon.Properties.WeaponType : "-";
            var _mw:String = this._PlayerState.CurrentMeleeWeapon != null ? this._PlayerState.CurrentMeleeWeapon.Properties.WeaponType : "-";
            var _tw:String = (this._PlayerState.CurrentThrowableWeapon != null && this._PlayerState.CurrentThrowableWeapon.Ammo > 0) ? this._PlayerState.CurrentThrowableWeapon.Properties.WeaponType : "-";
            var _indId:int = (this._indicationWeapon != null && this._indicationWeapon.GetUserData() != null) ? this._indicationWeapon.GetUserData().IDNumber : -1;
            var _standId:int = (this._standingOnObject != null && this._standingOnObject.GetUserData() != null) ? this._standingOnObject.GetUserData().IDNumber : -1;

            if(this._standingOnObject != null && this._standingOnObject.GetUserData() != null && this._standingOnObject.GetUserData().objectData != null && this._standingOnObject.GetUserData().objectData.IsElevator == true && GameMain.REC_TICK % 4 == 0)
            {
               var _ep:b2Vec2 = this._standingOnObject.GetPosition();
               var _ev:b2Vec2 = this._standingOnObject.GetLinearVelocity();
               var _eh:Number = this._standingOnObject.GetUserData().objectData.ShapeMC != null ? this._standingOnObject.GetUserData().objectData.ShapeMC.height : 0;
               trace("REC|EVT|" + GameMain.REC_TICK + "|ELEVATOR_STAND|" + this.PlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + _standId + "|" + (_ep.x * 30).toFixed(2) + "|" + (_ep.y * 30).toFixed(2) + "|" + _eh.toFixed(1) + "|" + _ev.y.toFixed(3));
            }

            var _near:String = "-";
            if(!this._bot || GameMain.REC_TICK % 4 == 0)
            {
               var _bestDist:Number = 36;
               var _dList:Array = this.m_world.DynamicHitBoxObjectList;
               var _di:int = 0;
               while(_di < _dList.length)
               {
                  var _db:b2Body = _dList[_di];
                  if(_db != null && _db.m_userData != null && _db.m_userData.destroyed != true)
                  {
                     var _bx:Number = _db.GetPosition().x * 30;
                     var _by:Number = _db.GetPosition().y * 30;
                     var _dx:Number = this._this_x - _bx;
                     var _dy:Number = (this._this_y - 9) - _by;
                     var _dist:Number = Math.sqrt(_dx * _dx + _dy * _dy);
                     if(_dist < _bestDist)
                     {
                        _bestDist = _dist;
                        var _bcls:String = getQualifiedClassName(_db.m_userData);
                        var _bod:* = _db.m_userData.objectData;
                        var _bw:Number = (_bod != null && _bod.CollisionMC != null) ? _bod.CollisionMC.width : 0;
                        var _bh:Number = (_bod != null && _bod.CollisionMC != null) ? _bod.CollisionMC.height : 0;
                        var _bhp:Number = _bod != null ? _bod.HP : -1;
                        _near = _db.m_userData.IDNumber + ":" + _bcls + ":" + _bx.toFixed(2) + ":" + _by.toFixed(2) + ":" + _dx.toFixed(2) + ":" + _dy.toFixed(2) + ":" + _bw.toFixed(1) + ":" + _bh.toFixed(1) + ":" + _bhp.toFixed(1);
                     }
                  }
                  _di++;
               }
            }

            var _grabNr:int = this._PlayerState.GrabbedPlayer ? this._PlayerState.GrabbedPlayerNr : -1;
            trace("REC|PLR2|" + GameMain.REC_TICK + "|" + this.PlayerNr + "|" + (this._bot ? 1 : 0) + "|" + _km + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + this._PlayerState.AirVelocityY.toFixed(3) + "|" + this.scaleX + "|" + this._PlayerAnimation.CurrentAnimationName + "|" + this._PlayerAnimation.CurrentFrame + "|" + this._PlayerAnimation.HelpRotation.toFixed(2) + "|" + this._PlayerAnimation.DollRotation.toFixed(2) + "|" + this._PlayerAnimation.WeaponFrame + "|" + _fl + "|" + this._PlayerState.CurrentAimPitch.toFixed(2) + "|" + this._PlayerState.CurrentAimAngle.toFixed(2) + "|" + this._PlayerState.AimMode + "|" + this._PlayerState.BackToIdleTimer + "|" + this._PlayerState.DrawDelay.toFixed(1) + "|" + this._PlayerState.CurrentWeaponCooldown.toFixed(1) + "|" + _grabNr + "|" + this._PlayerState.HP.toFixed(1) + "|" + this._PlayerState.SprintEnergy.toFixed(1) + "|" + this._PlayerState.BurnState.toFixed(1) + "|" + _probes + "|" + _rw + "," + _mw + "," + _tw + "|" + _indId + "|" + _standId + "|" + _near);
         }
         catch(e:*) {}
      }
"""

    last_brace = src.rfind("}")
    class_end = src.rfind("}", 0, last_brace)
    src = src[:class_end] + helper + "\n" + src[class_end:]

    return write_patched("Player.as", src)


def patch_contact_listener() -> str:
    src = read_as("Code/Box2D/Dynamics/b2ContactListener.as")

    src = replace_once(
        src,
        "   import Code.Data.ContactData;",
        "   import Code.Data.ContactData;\n   import Code.Handler.GameMain;\n   import flash.utils.getQualifiedClassName;",
        "b2ContactListener imports",
    )

    src = replace_once(
        src,
        "         if(_loc4_ >= 2)\n         {\n            this.CheckBodyImpact(param1.shape1.GetBody(),param1.shape2.GetBody(),param1,_loc2_,_loc4_);\n         }",
        """         if(_loc4_ >= 2)
         {
            if(GameMain.REC_LIVE)
            {
               try
               {
                  var _b1:b2Body = param1.shape1.GetBody();
                  var _b2:b2Body = param1.shape2.GetBody();
                  var _id1:int = (_b1.GetUserData() != null && _b1.GetUserData().IDNumber != undefined) ? _b1.GetUserData().IDNumber : -1;
                  var _id2:int = (_b2.GetUserData() != null && _b2.GetUserData().IDNumber != undefined) ? _b2.GetUserData().IDNumber : -1;
                  var _c1:String = _b1.GetUserData() != null ? getQualifiedClassName(_b1.GetUserData()) : "STATIC";
                  var _c2:String = _b2.GetUserData() != null ? getQualifiedClassName(_b2.GetUserData()) : "STATIC";
                  trace("REC|EVT|" + GameMain.REC_TICK + "|CONTACT_IMPACT|" + _id1 + "|" + _c1 + "|" + _id2 + "|" + _c2 + "|" + _loc4_.toFixed(2) + "|" + (param1.position.x * 30).toFixed(2) + "|" + (param1.position.y * 30).toFixed(2));
               }
               catch(e:*) {}
            }
            this.CheckBodyImpact(param1.shape1.GetBody(),param1.shape2.GetBody(),param1,_loc2_,_loc4_);
         }""",
        "b2ContactListener.Add impact hook",
    )

    return write_patched("b2ContactListener.as", src)


def patch_body_data() -> str:
    src = read_as("Code/Data/BodyData.as")

    src = replace_once(
        src,
        "   import Code.Handler.Deconstructer;",
        "   import Code.Handler.Deconstructer;\n   import Code.Handler.GameMain;\n   import flash.utils.getQualifiedClassName;",
        "BodyData imports",
    )

    target = """      public function Damage_Bullet(param1:Number) : void
      {
         this._lastDamage = DAMAGE_BULLET;
         this.Damage(param1 * this._resistance_bullet);
      }
      
      public function Damage_Fire(param1:Number) : void
      {
         this._lastDamage = DAMAGE_FIRE;
         this.Damage(param1 * this._resistance_fire);
      }
      
      public function Damage_Explosion(param1:Number) : void
      {
         this._lastDamage = DAMAGE_EXPLOSION;
         this.Damage(param1 * this._resistance_explosion);
      }
      
      public function Damage_Impact(param1:Number) : void
      {
         this._lastDamage = DAMAGE_IMPACT;
         this.Damage(param1 * this._resistance_impact);
      }"""

    replacement = """      private function _recLogDmg(kind:String, raw:Number, mult:Number, hpBefore:Number) : void
      {
         if(!GameMain.REC_LIVE) return;
         try
         {
            var _id:int = (this._body != null && this._body.m_userData != null) ? this._body.m_userData.IDNumber : -1;
            var _cls:String = this._mc != null ? getQualifiedClassName(this._mc) : "-";
            var _px:Number = this._body != null ? this._body.GetPosition().x * 30 : 0;
            var _py:Number = this._body != null ? this._body.GetPosition().y * 30 : 0;
            trace("REC|ITEM_DMG|" + GameMain.REC_TICK + "|" + _id + "|" + _cls + "|" + kind + "|" + raw.toFixed(2) + "|" + mult.toFixed(2) + "|" + hpBefore.toFixed(2) + "|" + this._hp.toFixed(2) + "|" + (this._indestructible ? 1 : 0) + "|" + _px.toFixed(2) + "|" + _py.toFixed(2));
         }
         catch(e:*) {}
      }

      public function Damage_Bullet(param1:Number) : void
      {
         var _hb:Number = this._hp;
         this._lastDamage = DAMAGE_BULLET;
         this.Damage(param1 * this._resistance_bullet);
         this._recLogDmg("BULLET", param1, this._resistance_bullet, _hb);
      }
      
      public function Damage_Fire(param1:Number) : void
      {
         var _hb:Number = this._hp;
         this._lastDamage = DAMAGE_FIRE;
         this.Damage(param1 * this._resistance_fire);
         this._recLogDmg("FIRE", param1, this._resistance_fire, _hb);
      }
      
      public function Damage_Explosion(param1:Number) : void
      {
         var _hb:Number = this._hp;
         this._lastDamage = DAMAGE_EXPLOSION;
         this.Damage(param1 * this._resistance_explosion);
         this._recLogDmg("EXPLOSION", param1, this._resistance_explosion, _hb);
      }
      
      public function Damage_Impact(param1:Number) : void
      {
         var _hb:Number = this._hp;
         this._lastDamage = DAMAGE_IMPACT;
         this.Damage(param1 * this._resistance_impact);
         this._recLogDmg("IMPACT", param1, this._resistance_impact, _hb);
      }"""

    src = replace_once(src, target, replacement, "BodyData damage hooks")
    return write_patched("BodyData.as", src)


def patch_deconstructer() -> str:
    src = read_as("Code/Handler/Deconstructer.as")

    src = replace_once(
        src,
        "   import Code.Box2D.Dynamics.Contacts.*;",
        "   import Code.Box2D.Dynamics.Contacts.*;\n   import flash.utils.getQualifiedClassName;",
        "Deconstructer imports",
    )

    src = replace_once(
        src,
        "            this._deconstructListener.push(param1);",
        """            this._deconstructListener.push(param1);
            if(GameMain.REC_LIVE)
            {
               try
               {
                  var _du:* = param1.GetUserData();
                  var _dcls:String = getQualifiedClassName(_du);
                  var _dod:* = _du.objectData;
                  var _pos:b2Vec2 = param1.GetPosition();
                  trace("REC|ITEM_DESTROY|" + GameMain.REC_TICK + "|" + _du.IDNumber + "|" + _dcls + "|" + (_dod != null ? _dod.LastDamage : -1) + "|" + ((_dod != null && _dod.ObjectOnFire) ? 1 : 0) + "|" + (_pos.x * 30).toFixed(2) + "|" + (_pos.y * 30).toFixed(2));
               }
               catch(e:*) {}
            }""",
        "Deconstructer.AddBody hook",
    )

    return write_patched("Deconstructer.as", src)


def patch_explosions() -> str:
    src = read_as("Code/Handler/Explosions.as")

    src = replace_once(
        src,
        '         this._Handler_Output.Trace("Explosion Triggered At (" + param2 + ", " + param3 + ")");',
        """         this._Handler_Output.Trace("Explosion Triggered At (" + param2 + ", " + param3 + ")");
         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|EXPLOSION|" + GameMain.REC_TICK + "|" + (param1 == "" ? "DEFAULT" : param1) + "|" + param2.toFixed(2) + "|" + param3.toFixed(2) + "|" + this.explosionPowerObjects + "|" + this.explosionPowerPlayers + "|" + this.explosionDamage + "|" + this.explosionDamagePlayers);
            }
            catch(e:*) {}
         }""",
        "Explosions.TriggerExplosionAt hook",
    )
    return write_patched("Explosions.as", src)


def patch_effects() -> str:
    src = read_as("Code/Handler/Effects.as")

    src = replace_once(
        src,
        '         if(param1.Effect != "")',
        """         if(GameMain.REC_LIVE && param1 != null && param1.Effect != "")
         {
            try
            {
               trace("REC|EFFECT|" + GameMain.REC_TICK + "|" + param1.Effect + "|" + param1.PosX.toFixed(2) + "|" + param1.PosY.toFixed(2) + "|" + param1.Rotation.toFixed(1) + "|" + param1.ScaleX.toFixed(2) + "|" + param1.ScaleY.toFixed(2) + "|" + param1.Alpha.toFixed(2));
            }
            catch(e:*) {}
         }
         if(param1.Effect != "")""",
        "Effects.AddParticle hook",
    )
    return write_patched("Effects.as", src)


def patch_projectiles_updater() -> str:
    src = read_as("Code/Handler/ProjectilesUpdater.as")

    src = replace_once(
        src,
        "         this._projectiles_mc.addChild(_loc6_.MC);",
        """         this._projectiles_mc.addChild(_loc6_.MC);
         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|PROJ|" + GameMain.REC_TICK + "|ROCKET|" + param2.toFixed(2) + "|" + param3.toFixed(2) + "|" + param4.toFixed(2) + "|" + (param5 != null ? param5.PlayerNr : -1));
            }
            catch(e:*) {}
         }""",
        "ProjectilesUpdater.NewRocket hook",
    )

    src = replace_once(
        src,
        "         this._projectiles_list.push(_loc6_);",
        """         this._projectiles_list.push(_loc6_);
         if(GameMain.REC_LIVE)
         {
            try
            {
               trace("REC|PROJ|" + GameMain.REC_TICK + "|" + param1.toUpperCase() + "|" + param2.toFixed(2) + "|" + param3.toFixed(2) + "|" + param4.toFixed(2) + "|" + (param5 != null ? param5.PlayerNr : -1));
            }
            catch(e:*) {}
         }""",
        "ProjectilesUpdater.NewProjectile hook",
    )
    return write_patched("ProjectilesUpdater.as", src)


def build_telemetry_swf(bot_arena_default: bool = False) -> int:
    if not os.path.exists(FFDEC):
        print(f"ERROR: FFDec CLI not found at {FFDEC}", file=sys.stderr)
        return 1
    if not os.path.exists(BASE_SWF):
        print(f"ERROR: Reference SWF not found at {BASE_SWF}", file=sys.stderr)
        return 1

    patches = [
        ("Superfighters_y8_idnet_locked_fp12_fla.MainTimeline", patch_main_timeline()),
        ("Code.Handler.GameMain", patch_game_main(bot_arena_default)),
        ("Code.Data.Players.PlayerAnimation", patch_player_animation()),
        ("Code.Data.Players.Player", patch_player()),
        ("Code.Box2D.Dynamics.b2ContactListener", patch_contact_listener()),
        ("Code.Data.BodyData", patch_body_data()),
        ("Code.Handler.Deconstructer", patch_deconstructer()),
        ("Code.Handler.Explosions", patch_explosions()),
        ("Code.Handler.Effects", patch_effects()),
        ("Code.Handler.ProjectilesUpdater", patch_projectiles_updater()),
    ]

    cmd = [FFDEC, "-replace", BASE_SWF, OUT_SWF]
    for class_name, file_path in patches:
        cmd.extend([class_name, file_path])

    mode_str = "BOT_ARENA" if bot_arena_default else "STANDARD"
    print(f"[INFO] Patching {len(patches)} ActionScript classes ({mode_str}) into {OUT_SWF}...")
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.stdout.strip():
        print(res.stdout.strip())
    if res.stderr.strip():
        print(res.stderr.strip(), file=sys.stderr)

    if res.returncode != 0 or not os.path.exists(OUT_SWF):
        print(f"[ERROR] FFDec failed with exit code {res.returncode}", file=sys.stderr)
        return res.returncode or 1

    print(f"[OK] Telemetry v2 SWF ready: {OUT_SWF} ({os.path.getsize(OUT_SWF):,} bytes)")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Build Telemetry v2 instrumented Superfighters SWF.")
    parser.add_argument(
        "--bot-arena",
        action="store_true",
        help="Start SWF with REC_BOT_ARENA enabled (records menu demo bots & auto-restarts finished Versus rounds).",
    )
    args = parser.parse_args()
    return build_telemetry_swf(bot_arena_default=args.bot_arena)


if __name__ == "__main__":
    sys.exit(main())
