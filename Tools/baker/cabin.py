"""Shared fit constants between the cars (car.py) and the people (humans.py).

The seated poses are baked once per body and used in every car, so the car interiors are built around these
numbers: the floor top is sill + 0.04, a seated person's pelvis sits *_HIP_H above it and the cushion top
CUSHION_DROP below the pelvis. bake.py measures the real values from the posed meshes and warns if the
HEAD_TOP_* constants drift.
"""

# body scale (Quaternius UBC models are 1.80 m / 1.74 m): erkek ~1.74 m, kadin ~1.63 m
HUMAN_SCALE = {False: 0.965, True: 0.935}

# rear passenger (CarSit_* clips): pelvis above the floor top, feet flat on the floor
REAR_HIP_H = 0.27
REAR_FEET_FWD = 0.10
# driver (Driving_Loop): head is aligned to cam_driver at runtime, which puts the pelvis about this high
DRIVER_HIP_H = 0.265
DRIVER_FEET_FWD = 0.30
# driver (Driving_Loop, scaled man): Head bone above the pelvis; runtime puts the Head bone 10 cm under cam_driver
DRIVER_HEAD_DY = 0.636

# pelvis above the (compressed) cushion top
CUSHION_DROP = 0.075

# seated man (CarSit pose, scaled): top of the hair relative to the pelvis (up, forward)
HEAD_TOP_DY = 0.855
HEAD_TOP_DZ = 0.16
# clearance kept between the hair and the roof liner
HEAD_CLEAR = 0.012

# the front passenger seat can be slid forward (legroom for the rear passenger)
FRONT_R_SEAT_FWD = 0.0

# driver package. The cockpit camera (cam_driver, the eye) stays where it was; the driver's body is drawn
# DRIVER_FWD ahead of it (he is hidden in the cockpit view) so his hands reach a wheel STEER_D ahead of the eye,
# and the front seats sit under/behind him.
DRIVER_FWD = 0.12
STEER_D = 0.45
