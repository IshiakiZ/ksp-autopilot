# Autopilot

A part that flies your craft for you. You pick a planet, a moon, an orbit, another craft or a spot on the ground, and it'll fly there on its own.

**Download:** [0.1.2 (pre-release)](https://github.com/IshiakiZ/ksp-autopilot/releases/latest) · [SpaceDock](https://spacedock.info/mod/5076/Autopilot) (needs [Keystone 0.16](https://github.com/IshiakiZ/ksp-keystone/releases/latest))

![The planner in the hangar: a trip to Duna](src/Autopilot/img/planner.jpg)

![The Autopilot on the side of a Kerbal X](src/Autopilot/img/part.jpg)

![Coming down on Duna](src/Autopilot/img/duna.jpg)

## What it flies

* **Rockets:** it does the launch, the staging and the orbit, goes to other planets and their moons, lands there, and can fly you back home too
* **Shuttles:** it takes them up to orbit and then glides them back down to the runway without engines
* **Planes:** jets and propeller planes take off, fly there and land on a runway or any flat ground, and seaplanes can use the water too
* **Spaceplanes:** it uses the jets first and then the rockets, and it also works with planes that carry a rocket up and drop it
* **Helicopters:** it flies them there and sets them down right on the spot
* **Hovering craft:** it can fly anything with engines that push straight up
* **Rovers:** it drives them there and goes around hills, water and buildings
* **Landers:** it can hop them over to another spot on a moon
* **Boats:** it sails them there
* **Docking:** it can fly to another craft and dock with it

## What you need

* KSP 1.12.x
* [Keystone](https://github.com/IshiakiZ/ksp-keystone) 0.16 or later

## How to install it

Put the `Autopilot` folder in `GameData`, next to `Keystone`.

## How to use it

1. When you build your craft in the hangar, add an **Autopilot** (a small box) or an **Autopilot Ring** (1.25, 2.5 or 3.75 m), and you'll find them under Pods.
2. Click its button on the toolbar, or right-click the part and press **Plan a trip**.
3. Pick a world on the left, or a craft under **Craft**, then choose **Orbit**, **Land** or **Fly by** and press **Add to trip**. If you want to land in one exact spot, just click it on the map.
4. On the right side you can see what the trip needs and what your craft has, and when you're ready, press **Go**.

A trip can have as many stops as you want. After it lands somewhere it waits for you to press **Go on**, unless you turn on **Keep going after landing**.

| | |
|---|---|
| **Cheapest, Balanced, Fastest** | How much fuel it uses to save time |
| **Height, Tilt** | How high and how tilted the orbit is, and if you leave them empty you get a low one |
| **Home** | Lands at the space center |
| **The dark part of the map** | Where it'll be night when you get there |

The light on the part is green while it's flying, amber when it needs you, and blue when you've set a trip.

## Good to know

* Your craft still has to be able to make the trip, so the window tells you what's missing, like fuel, legs, parachutes or a heat shield.
* Helicopters need two or more rotors on top, or one and a tail rotor, and it moves the blades itself.
* Electric planes and helicopters land and charge when the battery gets low, and then they keep going.
* If you put your flaps on an action group, it'll use them to take off and land.
* If it can't keep going, it stops and tells you why. You can also press **Stop** whenever you want to fly it yourself, and then **Go** to give it back.
* You can still warp yourself, and it'll stop in time for the next burn.
* Only use one autopilot at a time, so this one, MechJeb or kOS.
* If you have Natural Weather, it takes the wind into account.
* I can only test it on one PC (Windows 11 with an RTX 4080 Super), so if something goes wrong on yours, tell me what you flew and where it went.

## Feedback

Press **Feedback** on the mod's page in [Keystone](https://github.com/IshiakiZ/ksp-keystone), or [open an issue](https://github.com/IshiakiZ/ksp-autopilot/issues).

## License

[CC BY 4.0](LICENSE), so you can use it, change it and share it as long as you credit Ishiaki and link back here.
