-- Los cajeros ya no traen el permiso de descuentos: los descuentos y cambiar la lista de precios los autoriza un administrador.
-- A quien haga falta se le puede dar en Usuarios y privilegios.
DELETE FROM ROL_PERMISOS WHERE ROL = 'CAJERO' AND PERMISO = 'DESCUENTO';
DELETE FROM USUARIO_PERMISOS WHERE PERMISO = 'DESCUENTO' AND USUARIO_ID IN (SELECT ID FROM USUARIOS WHERE ROL = 'CAJERO');
