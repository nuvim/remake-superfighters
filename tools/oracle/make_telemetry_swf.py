"""Build an interactive telemetry-instrumented copy of Superfighters SWF.

Never modifies reference/superfighters.swf or decompiled/.
Outputs a playable SWF to tools/oracle/telemetry_superfighters.swf that bypasses
the offline sitelock/ID.NET loader while preserving normal menus, audio, HUD,
and human controls, emitting structured REC|... trace lines for Ruffle capture.
"""

from __future__ import annotations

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
            trace("REC|GAME_INIT|frame=" + currentFrame + "|loaded=" + framesLoaded);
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
         trace("REC|SESSION_BOOT|swf=superfighters|loaded=" + framesLoaded);
         stop();
      }""",
        src,
        count=1,
    )
    if n3 != 1:
        raise RuntimeError("Failed to patch frame1 in MainTimeline.as")

    return write_patched("MainTimeline.as", src)


def patch_game_main() -> str:
    src = read_as("Code/Handler/GameMain.as")

    src = replace_once(
        src,
        "   import flash.ui.*;",
        "   import flash.ui.*;\n   import flash.utils.getQualifiedClassName;",
        "GameMain imports",
    )

    src = replace_once(
        src,
        "      public static var DEBUG_MODE:Boolean = false;",
        """      public static var DEBUG_MODE:Boolean = false;
      public static var REC_TICK:int = 0;
      public static var REC_LIVE:Boolean = false;
      public static var REC_LVL:int = -1;""",
        "GameMain static telemetry fields",
    )

    src = replace_once(
        src,
        "         this._prevGameData = gameData;",
        """         this._prevGameData = gameData;
         REC_TICK = 0;
         REC_LIVE = !gameData.isMenuDemo;
         REC_LVL = gameData.lvl;
         try
         {
            var _pCount:int = gameData.pSetupData != null ? gameData.pSetupData.totalPlayers : 0;
            trace("REC|MATCH_START|lvl=" + gameData.lvl + "|mode=" + gameData.gameMode + "|players=" + _pCount + "|demo=" + (gameData.isMenuDemo ? 1 : 0));
         }
         catch(e:*) {}""",
        "GameMain.StartNewGame hook",
    )

    src = replace_once(
        src,
        """         this._Handler_Sounds.Update(this._Handler_Slowmo.Slowmotion);""",
        """         this._Handler_Sounds.Update(this._Handler_Slowmo.Slowmotion);
         REC_TICK++;
         if(REC_LIVE && (REC_TICK == 1 || REC_TICK % 24 == 0))
         {
            try
            {
               var _bList:Array = this.m_world.AllDynamicObjectList;
               var _parts:Array = [];
               var _bi:int = 0;
               var _maxBodies:int = _bList.length < 80 ? _bList.length : 80;
               while(_bi < _maxBodies)
               {
                  var _bd:b2Body = _bList[_bi];
                  if(_bd != null && _bd.m_userData != null && _bd.m_userData.destroyed != true)
                  {
                     var _od:* = _bd.m_userData.objectData;
                     var _cls:String = getQualifiedClassName(_bd.m_userData);
                     var _pos:b2Vec2 = _bd.GetPosition();
                     var _vel:b2Vec2 = _bd.GetLinearVelocity();
                     var _hpVal:Number = _od != null ? _od.HP : -1;
                     var _fireVal:int = (_od != null && _od.ObjectOnFire) ? 1 : 0;
                     var _dhbVal:int = (_od != null && _od.DrawHitBox) ? 1 : 0;
                     var _wVal:Number = (_od != null && _od.ShapeMC != null) ? _od.ShapeMC.width : 0;
                     var _hVal:Number = (_od != null && _od.ShapeMC != null) ? _od.ShapeMC.height : 0;
                     _parts.push(_bd.m_userData.IDNumber + ":" + _cls + ":" + (_pos.x * 30).toFixed(2) + ":" + (_pos.y * 30).toFixed(2) + ":" + _bd.GetAngle().toFixed(3) + ":" + _vel.x.toFixed(2) + ":" + _vel.y.toFixed(2) + ":" + _hpVal.toFixed(1) + ":" + _fireVal + ":" + _dhbVal + ":" + _wVal.toFixed(1) + ":" + _hVal.toFixed(1));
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
        "GameMain.Update tick + body snapshot hook",
    )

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

    src = replace_once(
        src,
        """         this._PlayerAnimation.ProgressAnimation(this._game_speed);
         this._PlayerBars.Update(this.x,this.y,this._dynamic_mc.scaleX);""",
        """         this._PlayerAnimation.ProgressAnimation(this._game_speed);
         this._PlayerBars.Update(this.x,this.y,this._dynamic_mc.scaleX);
         if(GameMain.REC_LIVE && !this._bot)
         {
            this._recEmitPlayerTick();
         }""",
        "Player.Update tick hook",
    )

    src = replace_once(
        src,
        '         this.DrainEnergy("SPRINT_DIVE");',
        """         this.DrainEnergy("SPRINT_DIVE");
         if(GameMain.REC_LIVE && !this._bot)
         {
            try
            {
               trace("REC|EVT|" + GameMain.REC_TICK + "|DIVE_START|" + this.PlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + this._PlayerState.AirVelocityY.toFixed(3) + "|" + this._PlayerState.DiveSpeed.toFixed(2) + "|" + (this._PlayerState.Sprinting ? 1 : 0) + "|" + (this._PlayerState.ShortDiveAvailable ? 1 : 0) + "|" + this._PlayerState.SprintEnergy.toFixed(1));
            }
            catch(e:*) {}
         }""",
        "Player.Dive hook",
    )

    src = replace_once(
        src,
        "         this._PlayerState.Rolling = true;",
        """         this._PlayerState.Rolling = true;
         if(GameMain.REC_LIVE && !this._bot)
         {
            try
            {
               trace("REC|EVT|" + GameMain.REC_TICK + "|ROLL_START|" + this.PlayerNr + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + (this._PlayerState.Sprinting ? 1 : 0) + "|" + this._PlayerState.SprintEnergy.toFixed(1));
            }
            catch(e:*) {}
         }""",
        "Player.Roll hook",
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

            var _near:String = "-";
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

            trace("REC|PLR|" + GameMain.REC_TICK + "|" + this.PlayerNr + "|" + _km + "|" + this._this_x.toFixed(2) + "|" + this._this_y.toFixed(2) + "|" + this._PlayerState.AirVelocityX.toFixed(3) + "|" + this._PlayerState.AirVelocityY.toFixed(3) + "|" + this.scaleX + "|" + this._PlayerAnimation.CurrentAnimationName + "|" + this._PlayerAnimation.CurrentFrame + "|" + this._PlayerAnimation.HelpRotation.toFixed(2) + "|" + this._PlayerAnimation.WeaponFrame + "|" + _fl + "|" + this._PlayerState.CurrentAimPitch.toFixed(2) + "|" + this._PlayerState.HP.toFixed(1) + "|" + this._PlayerState.SprintEnergy.toFixed(1) + "|" + this._PlayerState.BurnState.toFixed(1) + "|" + _probes + "|" + _rw + "," + _mw + "," + _tw + "|" + _indId + "|" + _near);
         }
         catch(e:*) {}
      }
"""

    last_brace = src.rfind("}")
    class_end = src.rfind("}", 0, last_brace)
    src = src[:class_end] + helper + "\n" + src[class_end:]

    return write_patched("Player.as", src)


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


def build_telemetry_swf() -> int:
    if not os.path.exists(FFDEC):
        print(f"ERROR: FFDec CLI not found at {FFDEC}", file=sys.stderr)
        return 1
    if not os.path.exists(BASE_SWF):
        print(f"ERROR: Reference SWF not found at {BASE_SWF}", file=sys.stderr)
        return 1

    patches = [
        ("Superfighters_y8_idnet_locked_fp12_fla.MainTimeline", patch_main_timeline()),
        ("Code.Handler.GameMain", patch_game_main()),
        ("Code.Data.Players.PlayerAnimation", patch_player_animation()),
        ("Code.Data.Players.Player", patch_player()),
        ("Code.Data.BodyData", patch_body_data()),
        ("Code.Handler.Deconstructer", patch_deconstructer()),
        ("Code.Handler.Explosions", patch_explosions()),
        ("Code.Handler.Effects", patch_effects()),
        ("Code.Handler.ProjectilesUpdater", patch_projectiles_updater()),
    ]

    cmd = [FFDEC, "-replace", BASE_SWF, OUT_SWF]
    for class_name, file_path in patches:
        cmd.extend([class_name, file_path])

    print(f"[INFO] Patching {len(patches)} ActionScript classes into {OUT_SWF}...")
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.stdout.strip():
        print(res.stdout.strip())
    if res.stderr.strip():
        print(res.stderr.strip(), file=sys.stderr)

    if res.returncode != 0 or not os.path.exists(OUT_SWF):
        print(f"[ERROR] FFDec failed with exit code {res.returncode}", file=sys.stderr)
        return res.returncode or 1

    print(f"[OK] Telemetry SWF ready: {OUT_SWF} ({os.path.getsize(OUT_SWF):,} bytes)")
    return 0


if __name__ == "__main__":
    sys.exit(build_telemetry_swf())
